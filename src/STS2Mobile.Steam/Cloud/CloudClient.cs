using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using SteamKit2;
using SteamKit2.Internal;
using STS2Mobile.Steam.Abstractions;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Network;

namespace STS2Mobile.Steam.Cloud;

/// <summary>
/// The signed-in player's Steam Cloud files for this game: listing, downloading, and the upload, batch and delete calls a Send uses
/// (the same requests other SteamKit2-based Steam Cloud clients send). Nothing here decides what to send: the write calls are only reached through <see cref="CloudSaveUploader"/>, after the player confirms a Send on screen.
/// </summary>
public sealed class CloudClient : IDisposable
{
    private const string Tag = "Cloud";
    private const uint PageSize = 500;
    // What Steam shows on a computer as where the files last came from.
    private const string MachineName = "iPhone";
    private const int Attempts = 3;
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(45);
    internal static readonly TimeSpan SingleCheckTimeout = TimeSpan.FromSeconds(15);
    private readonly ICloudCalls _calls;
    private readonly ILogger _logger;
    private readonly HttpClient _downloads;
    private readonly HttpClient _uploads;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly TimeSpan _singleCheckTimeout;

    public CloudClient(SteamConnection connection, ILogger logger)
        : this(new ConnectionCloudCalls(connection), SteamHttpClient.CreateForCloudDownloads(TransferTimeout),
            SteamHttpClient.CreateForCloudUploads(TransferTimeout), logger, Task.Delay)
    { }

    // Internal injection allows tests to run without contacting Steam.
    internal CloudClient(ICloudCalls calls, HttpClient downloads, HttpClient uploads, ILogger logger,
        Func<TimeSpan, CancellationToken, Task> wait, TimeSpan? singleCheckTimeout = null)
    {
        _calls = calls;
        _downloads = downloads;
        _uploads = uploads;
        _logger = logger;
        _wait = wait;
        _singleCheckTimeout = singleCheckTimeout ?? SingleCheckTimeout;
    }

    public async Task<IReadOnlyList<CloudFileInfo>> EnumerateAsync(CancellationToken cancellationToken = default, bool retry = true)
    {
        var byName = new Dictionary<string, CloudFileInfo>(StringComparer.Ordinal);
        var order = new List<string>();
        uint rawCount = 0;
        while (true)
        {
            uint startIndex = rawCount;
            var request = new CCloud_EnumerateUserFiles_Request { appid = SteamApp.Id, extended_details = true, start_index = startIndex, count = PageSize };
            var page = retry
                ? await RetryAsync(
                    () => _calls.SendAsync<CCloud_EnumerateUserFiles_Request, CCloud_EnumerateUserFiles_Response>(
                        "EnumerateUserFiles", request, cancellationToken).WaitAsync(cancellationToken),
                    "Listing cloud files", cancellationToken).ConfigureAwait(false)
                : await EnumeratePageOnceAsync(request, cancellationToken).ConfigureAwait(false);
            if (page.files is not { Count: > 0 }) break;
            rawCount += (uint)page.files.Count;
            foreach (var file in page.files)
            {
                string canonical = Canonicalize(file.filename ?? "");
                var info = new CloudFileInfo(
                    canonical,
                    (long)file.file_size,
                    DateTimeOffset.FromUnixTimeSeconds((long)file.timestamp),
                    file.file_sha ?? "",
                    string.Equals(canonical, file.filename, StringComparison.Ordinal) ? null : file.filename);
                if (byName.TryGetValue(canonical, out var existing))
                {
                    if (info.Timestamp > existing.Timestamp)
                    {
                        _logger.Warn(Tag, $"Duplicate cloud entry for {canonical}; keeping newer timestamp");
                        byName[canonical] = info;
                    }
                }
                else
                {
                    byName[canonical] = info;
                    order.Add(canonical);
                }
            }
            if (page.total_files > 0)
            {
                if (rawCount >= page.total_files) break;
            }
            else if (page.files.Count < PageSize)
            {
                break;
            }
        }
        var files = order.Select(name => byName[name]).ToList();
        _logger.Info(Tag, $"Enumerated {files.Count} cloud files");
        return files;
    }

    public Task<byte[]> DownloadAsync(string cloudName) => DownloadAsync(cloudName, CancellationToken.None);

    public Task<byte[]> DownloadAsync(string cloudName, CancellationToken cancellationToken)
    {
        string wireName = cloudName.StartsWith("user://", StringComparison.Ordinal) ? Canonicalize(cloudName) : cloudName;
        return RetryAsync(() => DownloadOnceAsync(wireName, cancellationToken), "Download of " + Canonicalize(cloudName), cancellationToken);
    }

    private async Task<byte[]> DownloadOnceAsync(string wireName, CancellationToken cancellationToken)
    {
        string canonical = Canonicalize(wireName);
        CCloud_ClientFileDownload_Response file;
        try
        {
            file = await _calls.SendAsync<CCloud_ClientFileDownload_Request, CCloud_ClientFileDownload_Response>(
                "ClientFileDownload", new CCloud_ClientFileDownload_Request { appid = SteamApp.Id, filename = wireName })
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (CloudRequestException error) when (error.Result == EResult.FileNotFound && !string.Equals(wireName, canonical, StringComparison.Ordinal))
        {
            file = await _calls.SendAsync<CCloud_ClientFileDownload_Request, CCloud_ClientFileDownload_Response>(
                "ClientFileDownload", new CCloud_ClientFileDownload_Request { appid = SteamApp.Id, filename = canonical })
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (file.is_explicit_delete)
            throw new FileNotFoundException($"Steam Cloud marked {canonical} as deleted.");
        if (file.encrypted)
            throw new NotSupportedException($"Steam Cloud file {canonical} is encrypted; encrypted cloud files are not supported.");
        if (file.file_size == 0 && file.raw_file_size == 0) return [];
        if (file.appid != SteamApp.Id || string.IsNullOrEmpty(file.url_host))
            throw new InvalidOperationException("Cloud download failed for " + canonical);

        string url = (file.use_https ? "https" : "http") + "://" + file.url_host + file.url_path;
        LogRefusal("download", url);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var header in file.request_headers) request.Headers.TryAddWithoutValidation(header.name, header.value);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TransferTimeout);
        byte[] content;
        try
        {
            using var response = await _downloads.SendAsync(request, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            content = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Downloading {canonical} timed out after {TransferTimeout.TotalSeconds:0} s.");
        }
        _logger.Info(Tag, $"Downloaded {canonical} ({content.Length} bytes, encrypted={file.encrypted}, file_size={file.file_size}, raw_file_size={file.raw_file_size})");

        // Steam stores larger files as a one-entry zip and reports both sizes.
        if (file.raw_file_size != 0 && file.raw_file_size != file.file_size && CloudCompression.IsZip(content))
        {
            int compressedLength = content.Length;
            content = CloudCompression.Decompress(content, file.raw_file_size);
            _logger.Info(Tag, $"Unzipped {canonical} ({compressedLength} -> {content.Length} bytes)");
        }
        return content;
    }

    /// <summary>Tells Steam which files a Send is about to write and remove, so a computer sees them as one change. Returns the batch id.</summary>
    public Task<ulong> BeginUploadBatchAsync(IReadOnlyCollection<string> uploads, IReadOnlyCollection<string> deletes, CancellationToken cancellationToken = default)
    {
        return RetryAsync(async () =>
        {
            var request = new CCloud_BeginAppUploadBatch_Request { appid = SteamApp.Id, machine_name = MachineName };
            request.files_to_upload.AddRange(uploads.Select(Canonicalize));
            request.files_to_delete.AddRange(deletes.Select(Canonicalize));
            var batch = await _calls.SendAsync<CCloud_BeginAppUploadBatch_Request, CCloud_BeginAppUploadBatch_Response>("BeginAppUploadBatch", request)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            _logger.Info(Tag, $"Began upload batch {batch.batch_id}: {uploads.Count} to write, {deletes.Count} to remove");
            return batch.batch_id;
        }, "Starting upload batch", cancellationToken);
    }

    /// <summary>Ends the batch <see cref="BeginUploadBatchAsync"/> began, saying whether all of it went through.</summary>
    public Task CompleteUploadBatchAsync(ulong batchId, bool succeeded) =>
        RetryAsync(async () =>
        {
            await _calls.SendAsync<CCloud_CompleteAppUploadBatch_Request, CCloud_CompleteAppUploadBatch_Response>("CompleteAppUploadBatchBlocking",
                new CCloud_CompleteAppUploadBatch_Request { appid = SteamApp.Id, batch_id = batchId, batch_eresult = (uint)(succeeded ? EResult.OK : EResult.Fail) })
                .ConfigureAwait(false);
            _logger.Info(Tag, $"Completed upload batch {batchId} (succeeded={succeeded})");
            return true;
        }, $"Completing upload batch {batchId}", CancellationToken.None);

    /// <summary>
    /// Writes one file. Returns false when Steam already has exactly this file and nothing was sent. Throws when the file is not in
    /// the cloud afterwards, whatever the reason.
    /// </summary>
    public Task<bool> UploadAsync(string cloudName, byte[] content, DateTimeOffset timestamp, ulong batchId, CancellationToken cancellationToken)
    {
        string name = Canonicalize(cloudName);
        return RetryAsync(() => UploadOnceAsync(name, content, timestamp, batchId, cancellationToken), "Upload of " + name, cancellationToken);
    }

    /// <summary>Removes one file. Only a Send the player confirmed reaches this, and never for run history (<see cref="CloudSaveUploader"/>).</summary>
    public Task DeleteAsync(string cloudName, ulong batchId, CancellationToken cancellationToken)
    {
        string name = Canonicalize(cloudName);
        return RetryAsync(async () =>
        {
            var request = new CCloud_ClientDeleteFile_Request { appid = SteamApp.Id, filename = name, is_explicit_delete = true };
            if (batchId != 0) request.upload_batch_id = batchId;
            await _calls.SendAsync<CCloud_ClientDeleteFile_Request, CCloud_ClientDeleteFile_Response>("ClientDeleteFile", request)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            _logger.Info(Tag, "Deleted " + name);
            return true;
        }, "Delete of " + name, cancellationToken);
    }

    public void Dispose()
    {
        _downloads.Dispose();
        _uploads.Dispose();
    }

    internal static string Canonicalize(string cloudName)
    {
        string normalized = cloudName.Replace("user://", "", StringComparison.Ordinal).Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized[2..];
        return normalized;
    }

    private static bool IsTransient(Exception error) => error switch
    {
        NetworkPolicyException => false,
        CloudRequestException cloud => cloud.Result is EResult.TooManyPending or EResult.Busy or EResult.ServiceUnavailable or EResult.TryAnotherCM or EResult.Timeout,
        HttpRequestException { StatusCode: HttpStatusCode status } => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError,
        HttpRequestException => true,
        TimeoutException => true,
        _ => false,
    };

    private async Task<CCloud_EnumerateUserFiles_Response> EnumeratePageOnceAsync(
        CCloud_EnumerateUserFiles_Request request, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_singleCheckTimeout);
        try
        {
            return await _calls.SendAsync<CCloud_EnumerateUserFiles_Request, CCloud_EnumerateUserFiles_Response>(
                "EnumerateUserFiles", request, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Listing cloud files timed out after {_singleCheckTimeout.TotalSeconds:0} s");
        }
    }

    /// <summary>Retries transient Steam Cloud throttling, server busy, network blips and transfer timeouts.</summary>
    private async Task<T> RetryAsync<T>(Func<Task<T>> action, string what, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return await action().ConfigureAwait(false); }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested && attempt < Attempts && IsTransient(error))
            {
                var pause = TimeSpan.FromSeconds(2 * attempt);
                _logger.Info(Tag, $"{what} failed transiently ({error.GetType().Name}), trying again in {pause.TotalSeconds:0} s");
                await _wait(pause, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> UploadOnceAsync(string name, byte[] content, DateTimeOffset timestamp, ulong batchId, CancellationToken cancellationToken)
    {
        byte[] sha1 = SHA1.HashData(content);
        var (body, compressed) = CloudCompression.Compress(content);
        var begin = new CCloud_ClientBeginFileUpload_Request
        {
            appid = SteamApp.Id,
            filename = name,
            file_size = (uint)body.Length,
            raw_file_size = (uint)content.Length,
            file_sha = sha1,
            time_stamp = (ulong)timestamp.ToUnixTimeSeconds(),
            platforms_to_sync = uint.MaxValue,
            can_encrypt = false,
            is_shared_file = false,
        };
        if (_calls.CellId != 0) begin.cell_id = _calls.CellId;
        if (batchId != 0) begin.upload_batch_id = batchId;
        CCloud_ClientBeginFileUpload_Response blocks;
        try
        {
            blocks = await _calls.SendAsync<CCloud_ClientBeginFileUpload_Request, CCloud_ClientBeginFileUpload_Response>("ClientBeginFileUpload", begin)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (CloudRequestException error) when (error.Result == EResult.DuplicateRequest)
        {
            _logger.Info(Tag, $"Skipped {name}: Steam Cloud already has it");
            return false;
        }

        ExceptionDispatchInfo? failure = null;
        try
        {
            foreach (var block in blocks.block_requests) await SendBlockAsync(name, block, body, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failure = ExceptionDispatchInfo.Capture(error);
        }

        // Steam is told how the transfer went either way, so a failed one is not left open.
        CCloud_ClientCommitFileUpload_Response commit;
        try
        {
            commit = await _calls.SendAsync<CCloud_ClientCommitFileUpload_Request, CCloud_ClientCommitFileUpload_Response>("ClientCommitFileUpload",
                new CCloud_ClientCommitFileUpload_Request { transfer_succeeded = failure == null, appid = SteamApp.Id, file_sha = sha1, filename = name })
                .ConfigureAwait(false);
        }
        catch (Exception error) when (failure != null)
        {
            _logger.Warn(Tag, $"Telling Steam the transfer of {name} failed did not work either: {error.GetType().Name}");
            failure.Throw();
            throw;
        }
        failure?.Throw();
        if (!commit.file_committed) throw new IOException($"Steam Cloud did not keep {name}.");
        _logger.Info(Tag, $"Wrote {name} ({content.Length} bytes, {blocks.block_requests.Count} blocks, compressed={compressed})");
        return true;
    }

    private async Task SendBlockAsync(string name, ClientCloudFileUploadBlockDetails block, byte[] body, CancellationToken cancellationToken)
    {
        // Steam's HTTP method numbers (EHTTPMethod): 3 is POST, 4 is PUT.
        HttpMethod method = block.http_method switch
        {
            3 => HttpMethod.Post,
            4 => HttpMethod.Put,
            _ => throw new InvalidDataException($"Steam asked for an upload with HTTP method {block.http_method}, which this app does not send."),
        };
        string url = (block.use_https ? "https" : "http") + "://" + block.url_host + block.url_path;
        LogRefusal("upload", url);
        byte[] data;
        if (block.explicit_body_data is { Length: > 0 } explicitBody) data = explicitBody;
        else if (block.block_offset <= (ulong)body.Length && block.block_length <= (ulong)body.Length - block.block_offset)
            data = body.AsSpan((int)block.block_offset, (int)block.block_length).ToArray();
        else throw new InvalidDataException($"Steam asked for a part of {name} that is not there.");
        // Log host only; path and query carry signed tokens.
        _logger.Info(Tag, $"Sending {data.Length} bytes of {name} by {method.Method} to {(Uri.TryCreate(url, UriKind.Absolute, out Uri? to) ? to.IdnHost : "an invalid address")}");

        using var request = new HttpRequestMessage(method, url) { Content = new ByteArrayContent(data) };
        // Do not inject a default Content-Type: presigned storage URLs may sign an empty Content-Type,
        // and adding an unexpected header can cause HTTP 403 SignatureDoesNotMatch.
        request.Content.Headers.ContentType = null;
        foreach (var header in block.request_headers)
        {
            if (request.Headers.TryAddWithoutValidation(header.name, header.value) ||
                header.name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            request.Content.Headers.Remove(header.name);
            request.Content.Headers.TryAddWithoutValidation(header.name, header.value);
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TransferTimeout);
        try
        {
            using var response = await _uploads.SendAsync(request, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Uploading {name} timed out after {TransferTimeout.TotalSeconds:0} s.");
        }
    }

    /// <summary>
    /// Logs why the network policy is about to refuse a Steam-supplied transfer address. The HTTP handler still enforces the policy;
    /// this only makes the refusal diagnosable, with the scheme, host and port only (the rest is signed).
    /// </summary>
    private void LogRefusal(string transfer, string url)
    {
        Uri? destination = Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) ? parsed : null;
        if (SteamNetworkPolicy.IsCloudStorage(destination)) return;
        if (SteamNetworkPolicy.DescribeRefusal(destination) is { } refusal)
            _logger.Info(Tag, $"The {transfer} destination is outside the Steam network policy: " + refusal);
    }
}
