namespace ServiceLib.Manager;

public enum NoticeSeverity { Information, Success, Warning, Error }

public sealed record UserNotice(string Content, NoticeSeverity Severity);

public class NoticeManager
{
    private static readonly Lazy<NoticeManager> _instance = new(() => new());
    public static NoticeManager Instance => _instance.Value;

    public void Enqueue(string? content, NoticeSeverity? severity = null)
    {
        if (content.IsNullOrEmpty())
        {
            return;
        }
        AppEvents.SendSnackMsgRequested.Publish(new UserNotice(content, severity ?? KnownSeverity(content)));
    }

    // Existing callers publish localized strings. Match exact resource values only;
    // don't infer importance from words in arbitrary remote or user-provided text.
    private static NoticeSeverity KnownSeverity(string message)
    {
        if (message == ResUI.OperationSuccess || message == ResUI.DicodeTunConnectedNotice
            || message == ResUI.SuccessfullyImportedCustomServer || message == ResUI.SuccessfullyImportedServerViaScan)
            return NoticeSeverity.Success;
        if (message == ResUI.OperationFailed || message == ResUI.DicodeTunFailedNotice
            || message == ResUI.FailedToRunCore || message == ResUI.FailedReadConfiguration
            || message == ResUI.FailedImportedCustomServer || message == ResUI.SudoIncorrectPasswordTip)
            return NoticeSeverity.Error;
        if (message == ResUI.DicodeNoReachable || message == ResUI.InsecureUrlProtocol
            || message == ResUI.InvalidUrlTip || message == ResUI.CheckServerSettings
            || message == ResUI.PleaseSelectServer || message == ResUI.FillCorrectDNSText)
            return NoticeSeverity.Warning;
        return NoticeSeverity.Information;
    }

    public void SendMessage(string? content)
    {
        if (content.IsNullOrEmpty())
        {
            return;
        }
        AppEvents.SendMsgViewRequested.Publish(content);
    }

    public void SendMessageEx(string? content)
    {
        if (content.IsNullOrEmpty())
        {
            return;
        }
        content = $"{DateTime.Now:yyyy/MM/dd HH:mm:ss} {content}";
        SendMessage(content);
    }

    public void SendMessageAndEnqueue(string? msg)
    {
        Enqueue(msg);
        SendMessage(msg);
    }

    /// <summary>
    /// Sends each error and warning in <paramref name="validatorResult"/> to the message panel
    /// and enqueues a summary snack notification (capped at 10 messages).
    /// Returns <c>true</c> when there were any messages so the caller can decide on early-return
    /// based on <see cref="NodeValidatorResult.Success"/>.
    /// </summary>
    public bool NotifyValidatorResult(NodeValidatorResult validatorResult)
    {
        var msgs = new List<string>([.. validatorResult.Errors, .. validatorResult.Warnings]);
        if (msgs.Count == 0)
        {
            return false;
        }
        foreach (var msg in msgs)
        {
            SendMessage(msg);
        }
        Enqueue(Utils.List2String(msgs.Take(10).ToList(), true),
            validatorResult.Errors.Count > 0 ? NoticeSeverity.Error : NoticeSeverity.Warning);
        return true;
    }
}
