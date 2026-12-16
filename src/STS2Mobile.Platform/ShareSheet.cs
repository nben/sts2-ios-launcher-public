namespace STS2Mobile.Platform;

/// <summary>iOS's share sheet for one file (<c>native/file_share.mm</c>). Off the phone it is unavailable.</summary>
public static unsafe class ShareSheet
{
    private static readonly delegate* unmanaged<byte*, int> ShareFunction = (delegate* unmanaged<byte*, int>)NativeExports.Find("sts2_share_file");

    public static bool Available => ShareFunction != null;

    /// <summary>Opens the sheet for <paramref name="path"/>. False when it cannot be shown.</summary>
    public static bool Open(string path)
    {
        if (!Available) return false;
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(path + "\0");
        fixed (byte* text = bytes) return ShareFunction(text) == 1;
    }
}
