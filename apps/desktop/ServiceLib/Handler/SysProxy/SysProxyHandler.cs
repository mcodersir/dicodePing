namespace ServiceLib.Handler.SysProxy;

public static class SysProxyHandler
{
    private static readonly string _tag = "SysProxyHandler";
    private static readonly Lazy<PacManager> _pacManager = new(() => new PacManager());

    public static Task<bool> UpdateSysProxy(Config config, bool forceDisable) =>
        UpdateSysProxy(config, forceDisable, null);

    // Only the Windows named-proxy recovery uses the live owner check.
    internal static async Task<bool> UpdateSysProxy(Config config, bool forceDisable, Func<bool>? stillOwned)
    {
        if (stillOwned?.Invoke() == false) return false;
        var type = config.SystemProxyItem.SysProxyType;

        if (stillOwned is not null && (forceDisable || type != ESysProxyType.ForcedChange || !OperatingSystem.IsWindows()))
            return false;

        if (forceDisable && type != ESysProxyType.Unchanged)
        {
            type = ESysProxyType.ForcedClear;
        }

        IReadOnlyList<ProxySettingWindows.WindowsProxyConnectionSnapshot> appliedWindowsSnapshots = [];
        try
        {
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            if (port <= 0)
            {
                return false;
            }
            switch (type)
            {
                case ESysProxyType.ForcedChange when Utils.IsWindows():
                    var (strProxy, strExceptions) = GetWindowsProxyString(config, port);
                    if (stillOwned?.Invoke() == false) return false;
                    if (stillOwned is not null)
                    {
                        if (!ProxySettingWindows.TrySetProxyWithRollback(
                                strProxy, strExceptions, 2, stillOwned, out appliedWindowsSnapshots))
                            return false;
                    }
                    else
                    {
                        ProxySettingWindows.SetProxy(strProxy, strExceptions, 2);
                    }
                    break;

                case ESysProxyType.ForcedChange when Utils.IsLinux():
                    var exceptions = SanitizeExceptions(config);
                    await ProxySettingLinux.SetProxy(Global.Loopback, port, exceptions);
                    break;

                case ESysProxyType.ForcedChange when Utils.IsMacOS():
                    var exceptions2 = SanitizeExceptions(config);
                    await ProxySettingOSX.SetProxy(Global.Loopback, port, exceptions2);
                    break;

                case ESysProxyType.ForcedClear when Utils.IsWindows():
                    ProxySettingWindows.UnsetProxy();
                    break;

                case ESysProxyType.ForcedClear when Utils.IsLinux():
                    await ProxySettingLinux.UnsetProxy();
                    break;

                case ESysProxyType.ForcedClear when Utils.IsMacOS():
                    await ProxySettingOSX.UnsetProxy();
                    break;

                case ESysProxyType.Pac when Utils.IsWindows():
                    await SetWindowsProxyPac(port);
                    break;
            }

            if (stillOwned?.Invoke() == false)
            {
                if (appliedWindowsSnapshots.Count > 0 && OperatingSystem.IsWindows())
                {
                    ProxySettingWindows.RollbackSnapshots(appliedWindowsSnapshots);
                }
                return false;
            }
            if (type != ESysProxyType.Pac && Utils.IsWindows())
            {
                _pacManager.Value.Stop();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            if (appliedWindowsSnapshots.Count > 0 && OperatingSystem.IsWindows())
            {
                ProxySettingWindows.RollbackSnapshots(appliedWindowsSnapshots);
            }
            // Preserve the existing manual contract, but do not claim a guarded
            // retry reached the named-proxy boundary if the OS write failed.
            if (stillOwned is not null) return false;
        }
        return true;
    }

    private static string SanitizeExceptions(Config config)
    {
        var exceptions = config.SystemProxyItem.SystemProxyExceptions;
        if (exceptions.IsNullOrEmpty())
        {
            return string.Empty;
        }

        var items = exceptions
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Replace(" ", string.Empty))
            .Where(item => item.Length > 0);

        return string.Join(',', items);
    }

    private static (string strProxy, string strExceptions) GetWindowsProxyString(Config config, int port)
    {
        var strExceptions = config.SystemProxyItem.SystemProxyExceptions.Replace(" ", "");
        if (config.SystemProxyItem.NotProxyLocalAddress)
        {
            strExceptions = $"<local>;{strExceptions}";
        }

        var strProxy = string.Empty;
        if (config.SystemProxyItem.SystemProxyAdvancedProtocol.IsNullOrEmpty())
        {
            strProxy = $"{Global.Loopback}:{port}";
        }
        else
        {
            strProxy = config.SystemProxyItem.SystemProxyAdvancedProtocol
                .Replace("{ip}", Global.Loopback)
                .Replace("{http_port}", port.ToString())
                .Replace("{socks_port}", port.ToString());
        }

        return (strProxy, strExceptions);
    }

    [SupportedOSPlatform("windows")]
    private static async Task SetWindowsProxyPac(int port)
    {
        var portPac = AppManager.Instance.GetLocalPort(EInboundProtocol.pac);
        await _pacManager.Value.StartAsync(port, portPac);
        var strProxy = $"{Global.HttpProtocol}{Global.Loopback}:{portPac}/pac?t={DateTime.Now.Ticks}";
        ProxySettingWindows.SetProxy(strProxy, "", 4);
    }
}
