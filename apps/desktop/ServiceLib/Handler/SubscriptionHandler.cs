namespace ServiceLib.Handler;

public static class SubscriptionHandler
{
    public static async Task UpdateProcess(Config config, string subId, bool blProxy, Func<bool, string, Task> updateFunc, CancellationToken cancellationToken = default)
    {
        await ProfileOperationCoordinator.Gate.WaitAsync(cancellationToken);
        try
        {
        await (updateFunc?.Invoke(false, ResUI.MsgUpdateSubscriptionStart) ?? Task.CompletedTask);
        var subItem = await AppManager.Instance.SubItems();

        if (subItem is not { Count: > 0 })
        {
            await (updateFunc?.Invoke(false, ResUI.MsgNoValidSubscription) ?? Task.CompletedTask);
            return;
        }

        var successCount = 0;
        foreach (var item in subItem)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!IsValidSubscription(item, subId))
                {
                    continue;
                }

                var hashCode = $"{item.Remarks}->";
                if (item.Enabled == false)
                {
                    await (updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgSkipSubscriptionUpdate}") ?? Task.CompletedTask);
                    continue;
                }

                if (item.Url.StartsWith("dicode-fox://", StringComparison.Ordinal)) {
                    var id = item.Url["dicode-fox://".Length..];
                    await FoxAccounts.RefreshAsync(id, true, cancellationToken);
                    await (updateFunc?.Invoke(false, item.Remarks + " · Fox account updated") ?? Task.CompletedTask);
                    successCount++; continue;
                }
                // Create download handler
                var downloadHandle = CreateDownloadHandler(item);
                await (updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgStartGettingSubscriptions}") ?? Task.CompletedTask);

                // Get all subscription content (main subscription + additional subscriptions)
                var result = await DownloadAllSubscriptions(config, item, blProxy, downloadHandle, cancellationToken);

                // Process download result
                cancellationToken.ThrowIfCancellationRequested();
                if (await ProcessDownloadResult(config, item.Id, result, hashCode, updateFunc))
                {
                    successCount++;
                }

                await (updateFunc?.Invoke(false, "-------------------------------------------------------") ?? Task.CompletedTask);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                var hashCode = $"{item.Remarks}->";
                Logging.SaveLog($"Subscription update failed: {ex.GetType().Name}");
                var detail = ex is SubscriptionDownloadException ? $": {ex.Message}" : "";
                await (updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgFailedImportSubscription}{detail}") ?? Task.CompletedTask);
                await (updateFunc?.Invoke(false, "-------------------------------------------------------") ?? Task.CompletedTask);
            }
        }

        await (updateFunc?.Invoke(successCount > 0, $"{ResUI.MsgUpdateSubscriptionEnd}") ?? Task.CompletedTask);
        }
        finally
        {
            ProfileOperationCoordinator.Gate.Release();
        }
    }

    private static bool IsValidSubscription(SubItem item, string subId)
    {
        var id = item.Id.TrimEx();
        var url = item.Url.TrimEx();

        if (id.IsNullOrEmpty() || url.IsNullOrEmpty())
        {
            return false;
        }

        if (subId.IsNotEmpty() && item.Id != subId)
        {
            return false;
        }

        if (!url.StartsWith(Global.HttpsProtocol) && !url.StartsWith(Global.HttpProtocol))
        {
            return false;
        }

        return true;
    }

    private static DownloadService CreateDownloadHandler(SubItem item)
    {
        if (!HttpRequestHeadersHelper.TryParse(item.RequestHeaders, out var requestHeaders))
        {
            throw new FormatException(ResUI.SubRequestHeadersInvalid);
        }

        return new DownloadService
        {
            AcceptHeader = "*/*",
            RedactStringDownloadErrors = true,
            RequestHeaders = requestHeaders
        };
    }

    private sealed class SubscriptionDownloadException(string message) : IOException(message);

    public static bool IsSecureConnectionFailure(Exception? failure)
    {
        for (var error = failure; error != null; error = error.InnerException)
        {
            if (error is System.Security.Authentication.AuthenticationException ||
                error is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError })
                return true;
        }
        return false;
    }

    private static async Task<string> DownloadSubscriptionContent(DownloadService downloadHandle, string url, bool blProxy, string userAgent, CancellationToken cancellationToken)
    {
        var tlsFailed = false;
        ErrorEventHandler onFailure = (_, args) => tlsFailed |= IsSecureConnectionFailure(args.GetException());
        downloadHandle.Error += onFailure;
        try
        {
            var result = await downloadHandle.TryDownloadString(url, blProxy, userAgent, cancellationToken);
            if (result.IsNotEmpty()) return result!;
            var fa = (ResUI.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "fa";
            throw new SubscriptionDownloadException((fa, tlsFailed) switch
            {
                (true, true) => "اتصال امن TLS به سرور اشتراک تأیید نشد. تاریخ دستگاه و زنجیرهٔ گواهی سرور را بررسی کنید. کانفیگ‌های قبلی حفظ شدند.",
                (true, false) => "دریافت اشتراک انجام نشد. اتصال شبکه یا آدرس اشتراک را بررسی کنید. کانفیگ‌های قبلی حفظ شدند.",
                (false, true) => "The subscription server’s TLS connection could not be verified. Check the device clock and server certificate chain. Existing profiles were kept.",
                _ => "The subscription could not be downloaded. Check the connection or subscription address. Existing profiles were kept.",
            });
        }
        finally
        {
            downloadHandle.Error -= onFailure;
        }
    }

    private static async Task<string> DownloadAllSubscriptions(Config config, SubItem item, bool blProxy, DownloadService downloadHandle, CancellationToken cancellationToken)
    {
        // Download main subscription content
        var result = await DownloadMainSubscription(config, item, blProxy, downloadHandle, cancellationToken);

        // Process additional subscription links (if any)
        if (item.ConvertTarget.IsNullOrEmpty() && item.MoreUrl.TrimEx().IsNotEmpty())
        {
            result = await DownloadAdditionalSubscriptions(item, result, blProxy, downloadHandle, cancellationToken);
        }

        return result;
    }

    private static async Task<string> DownloadMainSubscription(Config config, SubItem item, bool blProxy, DownloadService downloadHandle, CancellationToken cancellationToken)
    {
        // Prepare subscription URL and download directly
        var url = Utils.GetPunycode(item.Url.TrimEx());

        // If conversion is needed
        if (item.ConvertTarget.IsNotEmpty())
        {
            var subConvertUrl = config.ConstItem.SubConvertUrl.IsNullOrEmpty()
                ? Global.SubConvertUrls.FirstOrDefault()
                : config.ConstItem.SubConvertUrl;

            url = string.Format(subConvertUrl!, Utils.UrlEncode(url));

            if (!url.Contains("target="))
            {
                url += $"&target={item.ConvertTarget}";
            }

            if (!url.Contains("config="))
            {
                url += $"&config={Global.SubConvertConfig.FirstOrDefault()}";
            }
        }

        // Download and return result directly
        var content = await DownloadSubscriptionContent(downloadHandle, url, blProxy, item.UserAgent, cancellationToken);
        if (item.ConvertTarget.IsNullOrEmpty()
            && downloadHandle.LastResponseHeaders.TryGetValue("subscription-userinfo", out var userInfo))
        {
            ApplySubscriptionUserInfo(item, userInfo);
            await ConfigHandler.AddSubItem(config, item);
        }
        return content;
    }

    private static void ApplySubscriptionUserInfo(SubItem item, string header)
    {
        var values = header.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(x => x.Length == 2 && long.TryParse(x[1], out _))
            .ToDictionary(x => x[0].ToLowerInvariant(), x => long.Parse(x[1]));
        item.UploadBytes = values.GetValueOrDefault("upload");
        item.DownloadBytes = values.GetValueOrDefault("download");
        item.TotalBytes = values.GetValueOrDefault("total");
        item.ExpireUnix = values.GetValueOrDefault("expire");
    }

    private static async Task<string> DownloadAdditionalSubscriptions(SubItem item, string mainResult, bool blProxy, DownloadService downloadHandle, CancellationToken cancellationToken)
    {
        var result = mainResult;

        // If main subscription result is Base64 encoded, decode it first
        if (result.IsNotEmpty() && Utils.IsBase64String(result))
        {
            result = Utils.Base64Decode(result);
        }

        // Process additional URL list
        var lstUrl = item.MoreUrl.TrimEx().Split(",") ?? [];
        foreach (var it in lstUrl)
        {
            var url2 = Utils.GetPunycode(it);
            if (url2.IsNullOrEmpty())
            {
                continue;
            }

            var additionalResult = await DownloadSubscriptionContent(downloadHandle, url2, blProxy, item.UserAgent, cancellationToken);

            if (additionalResult.IsNotEmpty())
            {
                // Process additional subscription results, add to main result
                if (Utils.IsBase64String(additionalResult))
                {
                    result += Environment.NewLine + Utils.Base64Decode(additionalResult);
                }
                else
                {
                    result += Environment.NewLine + additionalResult;
                }
            }
        }

        return result;
    }

    private static async Task<bool> ProcessDownloadResult(Config config, string id, string result, string hashCode, Func<bool, string, Task> updateFunc)
    {
        if (result.IsNullOrEmpty())
        {
            await (updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgSubscriptionDecodingFailed}") ?? Task.CompletedTask);
            return false;
        }

        await (updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgGetSubscriptionSuccessfully}") ?? Task.CompletedTask);

        await (updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgStartParsingSubscription}") ?? Task.CompletedTask);

        // Add servers to configuration
        var ret = await ConfigHandler.AddBatchServers(config, result, id, true);
        if (ret > 0) await ConfigHandler.DedupServerList(config, id);
        if (ret <= 0)
        {
            Logging.SaveLog("FailedImportSubscription");
            // The payload can contain private subscription or proxy credentials.
        }

        // Update completion message
        await (updateFunc?.Invoke(false, ret > 0
                ? $"{hashCode}{ResUI.MsgUpdateSubscriptionEnd}"
                : $"{hashCode}{ResUI.MsgFailedImportSubscription}") ?? Task.CompletedTask);

        return ret > 0;
    }
}
