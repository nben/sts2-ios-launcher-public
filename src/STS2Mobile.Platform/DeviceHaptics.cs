namespace STS2Mobile.Platform;

/// <summary>Native iOS haptic feedback (<c>native/haptics.mm</c>); no-op off iOS.</summary>
public static unsafe class DeviceHaptics
{
    public static void Selection() => Impact(0);
    public static void PrimaryTap() => Impact(1);
    public static void LightTap() => Impact(2);

    public static void Success() => Notify(0);
    public static void Warning() => Notify(1);
    public static void Error() => Notify(2);

    private static void Impact(int style)
    {
        var call = (delegate* unmanaged<int, void>)NativeExports.Find("sts2_haptic_impact");
        if (call != null) call(style);
    }

    private static void Notify(int kind)
    {
        var call = (delegate* unmanaged<int, void>)NativeExports.Find("sts2_haptic_notify");
        if (call != null) call(kind);
    }
}
