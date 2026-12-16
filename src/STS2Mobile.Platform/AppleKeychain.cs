using System.Runtime.InteropServices;

namespace STS2Mobile.Platform;

// All keys are device-local and inaccessible while the device is locked.
public sealed unsafe partial class AppleKeychain
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint CFStringEncodingUtf8 = 0x08000100;
    private const int ErrSecParam = -50;
    private const int ErrSecNotAvailable = -25291;
    private const int ErrSecAuthFailed = -25293;
    private const int ErrSecDuplicateItem = -25299;
    private const int ErrSecItemNotFound = -25300;
    private const int ErrSecDecode = -26275;
    private const nuint SecAccessControlUserPresence = 1;
    private readonly string _service;
    private static readonly nint SecurityHandle = NativeLibrary.Load(Security);
    private static readonly nint CoreHandle = NativeLibrary.Load(CoreFoundation);
    public AppleKeychain(string service) => _service = service;

    public static string ApplicationIdentifier()
    {
        nint bundle = CFBundleGetMainBundle();
        nint identifier = bundle == 0 ? 0 : CFBundleGetIdentifier(bundle);
        if (identifier == 0) throw new InvalidOperationException("App bundle identifier is unavailable.");
        byte* buffer = stackalloc byte[1024];
        if (CFStringGetCString(identifier, buffer, 1024, CFStringEncodingUtf8) == 0)
            throw new InvalidOperationException("App bundle identifier cannot be read.");
        return Marshal.PtrToStringUTF8((nint)buffer)
            ?? throw new InvalidOperationException("App bundle identifier is empty.");
    }

    [LibraryImport(CoreFoundation)] private static partial nint CFBundleGetMainBundle();
    [LibraryImport(CoreFoundation)] private static partial nint CFBundleGetIdentifier(nint bundle);
    [LibraryImport(CoreFoundation)] private static partial byte CFStringGetCString(nint text, byte* buffer, nint size, uint encoding);

    private static nint Constant(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(SecurityHandle, name));
    private static nint String(string value) => CFStringCreateWithCString(0, value, CFStringEncodingUtf8);
    private nint Query(string account)
    {
        nint query = CFDictionaryCreateMutable(0, 0, NativeLibrary.GetExport(CoreHandle, "kCFTypeDictionaryKeyCallBacks"),
            NativeLibrary.GetExport(CoreHandle, "kCFTypeDictionaryValueCallBacks"));
        nint service = String(_service), name = String(account);
        try
        {
            CFDictionarySetValue(query, Constant("kSecClass"), Constant("kSecClassGenericPassword"));
            CFDictionarySetValue(query, Constant("kSecAttrService"), service);
            CFDictionarySetValue(query, Constant("kSecAttrAccount"), name);
        }
        finally { CFRelease(service); CFRelease(name); }
        return query;
    }

    public byte[]? Read(string account)
    {
        nint query = Query(account), result = 0;
        try
        {
            CFDictionarySetValue(query, Constant("kSecReturnData"), Marshal.ReadIntPtr(NativeLibrary.GetExport(CoreHandle, "kCFBooleanTrue")));
            int status = SecItemCopyMatching(query, out result);
            if (status == ErrSecItemNotFound) return null;
            if (status != 0) throw new InvalidOperationException("Keychain read failed with status " + status);
            int length = checked((int)CFDataGetLength(result));
            var bytes = new byte[length];
            Marshal.Copy(CFDataGetBytePtr(result), bytes, 0, length);
            return bytes;
        }
        finally { if (result != 0) CFRelease(result); CFRelease(query); }
    }

    public void Write(string account, byte[] bytes)
    {
        nint query = Query(account), value = 0, attributes = 0;
        try
        {
            fixed (byte* pointer = bytes) value = CFDataCreate(0, pointer, bytes.Length);
            attributes = CFDictionaryCreateMutable(0, 0, NativeLibrary.GetExport(CoreHandle, "kCFTypeDictionaryKeyCallBacks"),
                NativeLibrary.GetExport(CoreHandle, "kCFTypeDictionaryValueCallBacks"));
            CFDictionarySetValue(attributes, Constant("kSecValueData"), value);
            int status = SecItemUpdate(query, attributes);
            if (status == ErrSecItemNotFound)
            {
                CFDictionarySetValue(query, Constant("kSecValueData"), value);
                CFDictionarySetValue(query, Constant("kSecAttrAccessible"), Constant("kSecAttrAccessibleWhenUnlockedThisDeviceOnly"));
                status = SecItemAdd(query, 0);
            }
            if (status != 0) throw new InvalidOperationException("Keychain write failed with status " + status);
        }
        finally { if (value != 0) CFRelease(value); if (attributes != 0) CFRelease(attributes); CFRelease(query); }
    }

    internal static bool IsPasscodeUnavailable(int status) =>
        status is ErrSecAuthFailed or ErrSecNotAvailable or ErrSecParam or ErrSecDecode;

    /// <summary>
    /// Stores a new item in place of any old one at <paramref name="account"/>, adding before deleting so a Keychain error other
    /// than a duplicate leaves the existing item intact. With <paramref name="askOwner"/>, reading it back asks for Face ID,
    /// Touch ID or the passcode. When <paramref name="askOwner"/> is true and <paramref name="allowUnlockedFallback"/>
    /// is false, returns false without writing or deleting if the device has no passcode. Otherwise throws on Keychain failure and sets
    /// <paramref name="locked"/> to whether reading the item back asks the owner.
    /// </summary>
    public bool TryReplace(string account, byte[] bytes, bool askOwner, bool allowUnlockedFallback, out bool locked)
    {
        nint value = 0;
        try
        {
            fixed (byte* pointer = bytes) value = CFDataCreate(0, pointer, bytes.Length);
            return TryReplaceCore(
                account,
                askOwner,
                allowUnlockedFallback,
                (name, requireOwner) => Add(name, value, requireOwner),
                Delete,
                out locked);
        }
        finally { if (value != 0) CFRelease(value); }
    }

    internal static bool TryReplaceCore(
        string account,
        bool askOwner,
        bool allowUnlockedFallback,
        Func<string, bool, int> add,
        Action<string> delete,
        out bool locked)
    {
        if (askOwner)
        {
            int lockedStatus = AddOrReplace(account, askOwner: true, add, delete);
            if (lockedStatus == 0)
            {
                locked = true;
                return true;
            }
            if (!IsPasscodeUnavailable(lockedStatus))
                throw new InvalidOperationException("Keychain write failed with status " + lockedStatus);
            if (!allowUnlockedFallback)
            {
                locked = false;
                return false;
            }
        }
        int status = AddOrReplace(account, askOwner: false, add, delete);
        if (status != 0) throw new InvalidOperationException("Keychain write failed with status " + status);
        locked = false;
        return true;
    }

    private static int AddOrReplace(string account, bool askOwner, Func<string, bool, int> add, Action<string> delete)
    {
        int status = add(account, askOwner);
        if (status == ErrSecDuplicateItem)
        {
            delete(account);
            status = add(account, askOwner);
        }
        return status;
    }

    private int Add(string account, nint value, bool askOwner)
    {
        nint query = Query(account), control = 0, error = 0;
        try
        {
            CFDictionarySetValue(query, Constant("kSecValueData"), value);
            if (askOwner)
            {
                // The passcode class makes the add fail on a device without a passcode, where the caller then stores it unprotected.
                control = SecAccessControlCreateWithFlags(0, Constant("kSecAttrAccessibleWhenPasscodeSetThisDeviceOnly"), SecAccessControlUserPresence, out error);
                if (control == 0) return ErrSecParam;
                CFDictionarySetValue(query, Constant("kSecAttrAccessControl"), control);
            }
            else CFDictionarySetValue(query, Constant("kSecAttrAccessible"), Constant("kSecAttrAccessibleWhenUnlockedThisDeviceOnly"));
            return SecItemAdd(query, 0);
        }
        finally { if (control != 0) CFRelease(control); if (error != 0) CFRelease(error); CFRelease(query); }
    }

    public void Delete(string account)
    {
        nint query = Query(account);
        try
        {
            int status = SecItemDelete(query);
            if (status != 0 && status != ErrSecItemNotFound) throw new InvalidOperationException("Keychain delete failed with status " + status);
        }
        finally { CFRelease(query); }
    }

    [LibraryImport(CoreFoundation, StringMarshalling = StringMarshalling.Utf8)] private static partial nint CFStringCreateWithCString(nint allocator, string text, uint encoding);
    [LibraryImport(CoreFoundation)] private static partial nint CFDictionaryCreateMutable(nint allocator, nint capacity, nint keys, nint values);
    [LibraryImport(CoreFoundation)] private static partial void CFDictionarySetValue(nint dictionary, nint key, nint value);
    [LibraryImport(CoreFoundation)] private static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);
    [LibraryImport(CoreFoundation)] private static partial nint CFDataGetLength(nint data);
    [LibraryImport(CoreFoundation)] private static partial nint CFDataGetBytePtr(nint data);
    [LibraryImport(CoreFoundation)] private static partial void CFRelease(nint value);
    [LibraryImport(Security)] private static partial int SecItemCopyMatching(nint query, out nint result);
    [LibraryImport(Security)] private static partial int SecItemAdd(nint query, nint result);
    [LibraryImport(Security)] private static partial int SecItemUpdate(nint query, nint attributes);
    [LibraryImport(Security)] private static partial int SecItemDelete(nint query);
    [LibraryImport(Security)] private static partial nint SecAccessControlCreateWithFlags(nint allocator, nint protection, nuint flags, out nint error);
}
