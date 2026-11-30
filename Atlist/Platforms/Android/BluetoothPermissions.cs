namespace Atlist;

using global::Android;

// The runtime Bluetooth permissions Android asks the user for.
// Android 12+ (API 31): "Nearby devices" (scan + connect). Older: location, which used to cover BLE scanning.
public class BluetoothPermissions : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        OperatingSystem.IsAndroidVersionAtLeast(31)
            ? new[] { (Manifest.Permission.BluetoothScan, true), (Manifest.Permission.BluetoothConnect, true) }
            : new[] { (Manifest.Permission.AccessFineLocation, true) };
}
