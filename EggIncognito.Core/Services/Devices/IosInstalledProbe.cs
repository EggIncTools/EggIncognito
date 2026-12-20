namespace EggIncognito.Core.Services.Devices;

public static class IosInstalledProbe {
    public static async Task<DeviceProbeResult> ReadAsync(
        IProcessRunner runner, SshDeviceConnection? ssh, DeviceTarget target,
        Action<DeviceProbeResult, DeviceProbeResult>? onFallback, CancellationToken ct) {
        var usbmux = await new IosDeviceProbe(runner, target.Target, target.Package).ProbeAsync(ct);
        if (usbmux.Reachable || ssh is null) return usbmux;

        var overSsh = await new IosSshVersionProbe(ssh, target.Package).ProbeAsync(ct);
        if (!overSsh.Reachable) return usbmux;

        onFallback?.Invoke(usbmux, overSsh);
        return overSsh;
    }
}
