using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Components.Pages;

public partial class ForgotPassword : IAsyncDisposable
{
    [SupplyParameterFromQuery(Name = "returnUrl")] public string? ReturnUrl { get; set; }
    private enum RecoveryStep { Email, Verify, Password, Complete }
    private static readonly string[] StepNames = ["Email", "Verify", "Reset"];
    private RecoveryStep step;
    private ElementReference card, mainForm, resendForm;
    private IJSObjectReference? module;
    private readonly CancellationTokenSource lifetime = new();
    private Task? timerTask;
    private DateTimeOffset? deadline, resendAfter, requestAfter;
    private string? feedbackTitle, feedbackText, pendingFocus;
    private readonly HashSet<string> invalidFields = [];
    private bool feedbackError, busy, ready, showPasswords, disposed;
    private bool Available => RecoveryOptions.Value.Enabled;
    private bool CanSubmit => Available && ready && !busy && (requestAfter is null || Clock.GetUtcNow() >= requestAfter);
    private string PasswordType => showPasswords ? "text" : "password";
    private int StepNumber => (int)step;
    private int ResendSeconds => Seconds(resendAfter);
    private string Remaining => deadline is null ? "00:00" : TimeSpan.FromSeconds(Seconds(deadline)).ToString(@"mm\:ss");
    private int Seconds(DateTimeOffset? time) => time is null ? 0 : Math.Max(0, (int)Math.Ceiling((time.Value - Clock.GetUtcNow()).TotalSeconds));
    private string Heading => step switch { RecoveryStep.Verify => "Check your email", RecoveryStep.Password => "Choose a new password", RecoveryStep.Complete => "You're ready to sign in", _ => "Forgot your password?" };
    private string Description => step switch
    {
        RecoveryStep.Verify => "Verify your company mailbox to continue.",
        RecoveryStep.Password => "Keep your new password private and unique to ProjectLens.",
        RecoveryStep.Complete => "Your account is ready with your new password.",
        _ => "Recover access using your registered company email."
    };
    private string LoginUrl => "/login?returnUrl=" + Uri.EscapeDataString(
        !string.IsNullOrWhiteSpace(ReturnUrl) && Uri.IsWellFormedUriString(ReturnUrl, UriKind.Relative) &&
        ReturnUrl.StartsWith('/') && !ReturnUrl.StartsWith("//") ? ReturnUrl : "/");
    private string Invalid(string field) => invalidFields.Contains(field).ToString().ToLowerInvariant();
    private string Help(string field, string help) => help + (invalidFields.Contains(field) ? " recovery-feedback" : "");
    private void GoToSignIn() => Navigation.NavigateTo(LoginUrl, forceLoad: true);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                module = await JS.InvokeAsync<IJSObjectReference>("import", "./Components/Pages/ForgotPassword.razor.js");
                await module.InvokeVoidAsync("initializeOtp", card);
                if (Available)
                {
                    var state = await module.InvokeAsync<BrowserResult>("getState");
                    switch (state.Code)
                    {
                        case "verify": SetStep(RecoveryStep.Verify, state.ExpiresAtUtc); resendAfter = Clock.GetUtcNow().AddSeconds(60); break;
                        case "reset": SetStep(RecoveryStep.Password, state.ExpiresAtUtc); break;
                        case "expired": Expire(); break;
                        case "email": pendingFocus = "recovery-email"; break;
                        default: SetError("Could not prepare recovery", "Reload this page, or contact your administrator for help signing in."); break;
                    }
                }
                ready = true;
                StateHasChanged();
            }
            catch (JSDisconnectedException) { return; }
            catch (JSException) { SetError("Could not prepare recovery", "Reload this page to try again."); StateHasChanged(); }
        }
        if (pendingFocus is not null && module is not null && !disposed)
        {
            var id = pendingFocus; pendingFocus = null;
            try { await module.InvokeVoidAsync("focus", card, id); }
            catch (JSDisconnectedException) { }
        }
    }

    private async Task SubmitAsync(string action)
    {
        if (!CanSubmit || module is null || action == "resend" && ResendSeconds > 0) return;
        busy = true;
        invalidFields.Clear(); feedbackTitle = feedbackText = null;
        try
        {
            var response = await module.InvokeAsync<BrowserResult>("submit", action == "resend" ? resendForm : mainForm, action);
            if (disposed) return;
            switch (response.Code)
            {
                case "native-validation": break;
                case "requested":
                    SetStep(RecoveryStep.Verify, response.ExpiresAtUtc);
                    if (step != RecoveryStep.Verify) break;
                    resendAfter = Clock.GetUtcNow().AddSeconds(60);
                    feedbackTitle = "Check your company inbox";
                    feedbackText = "A recovery code has been requested for your registered email. Delivery is subject to sending limits. Use the latest code.";
                    break;
                case "verified": SetStep(RecoveryStep.Password, response.ExpiresAtUtc); break;
                case "reset": SetStep(RecoveryStep.Complete, null); break;
                case "company-email-required": SetError("Use your company email", "Enter the registered address ending in @diracetechnology.com.", "email"); break;
                case "email-not-registered":
                    SetStep(RecoveryStep.Email, null);
                    resendAfter = null;
                    SetError("Email not registered", "This email address is not registered. Check the address or contact your administrator.", "email"); break;
                case "invalid-or-expired-code": SetError("Check your recovery code", "That code is invalid or expired. Use the latest code, or request a new one.", "otp"); break;
                case "invalid-or-expired-session": Expire(); break;
                case "password-rules": SetError("Check your new password", $"Use {StaffPasswordRules.MinimumLength}–{StaffPasswordRules.MaximumLength} characters, not only spaces.", "newPassword"); break;
                case "confirmation": SetError("Passwords do not match", "Enter the same new password in both fields.", "newPassword", "confirmPassword"); break;
                case "form-expired": SetError("Reload this page", "The form has expired. Reload to continue your recovery session."); break;
                case "invalid-form": SetError("Check the form", "Fill in all required fields and try again."); break;
                case "rate-limit":
                    requestAfter = Clock.GetUtcNow().AddSeconds(Math.Max(60, response.RetryAfterSeconds));
                    EnsureTimer(); SetError("Please wait before trying again", "Too many recovery requests were made. Wait up to 15 minutes, then try again."); break;
                case "unavailable": SetError("Recovery is currently unavailable", "Try again later, or contact your administrator for help signing in."); break;
                default: SetError("Could not confirm your request", action == "reset"
                    ? "Try signing in with your new password. If that does not work, start recovery again."
                    : "Check your connection. Wait a minute, then try again."); break;
            }
        }
        catch (JSDisconnectedException) { }
        catch (JSException) { SetError("Could not confirm your request", "Reload this page. If you were resetting your password, try signing in with the new password."); }
        finally { busy = false; }
    }

    private void SetStep(RecoveryStep next, DateTimeOffset? expires)
    {
        if (next is RecoveryStep.Verify or RecoveryStep.Password && (expires is null || expires <= Clock.GetUtcNow())) { Expire(); return; }
        step = next; deadline = expires; showPasswords = false;
        feedbackTitle = feedbackText = null; feedbackError = false; invalidFields.Clear();
        pendingFocus = next switch { RecoveryStep.Verify => "recovery-otp", RecoveryStep.Password => "recovery-password", _ => "recovery-heading" };
        if (expires is not null) EnsureTimer();
    }
    private void StartAgain()
    {
        step = RecoveryStep.Email; deadline = null; showPasswords = false;
        feedbackTitle = feedbackText = null; invalidFields.Clear(); pendingFocus = "recovery-email";
    }
    private void Expire()
    {
        StartAgain(); SetError("Your recovery session expired", "Enter your company email to start again.");
    }
    private void SetError(string title, string text, params string[] fields)
    {
        feedbackTitle = title; feedbackText = text; feedbackError = true;
        invalidFields.Clear(); foreach (var field in fields) invalidFields.Add(field);
        pendingFocus = fields.FirstOrDefault() switch
        { "email" => "recovery-email", "otp" => "recovery-otp", "newPassword" => "recovery-password", _ => "recovery-heading" };
    }
    private void EnsureTimer() => timerTask ??= TickAsync();
    private async Task TickAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), Clock);
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                await InvokeAsync(() =>
                {
                    if (disposed) return;
                    // Let an in-flight request finish; the backend decides whether it met the deadline.
                    if (!busy && deadline is not null && Clock.GetUtcNow() >= deadline) Expire();
                    StateHasChanged();
                });
                if (deadline is null && (requestAfter is null || Clock.GetUtcNow() >= requestAfter)) break;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { timerTask = null; }
    }
    public async ValueTask DisposeAsync()
    {
        disposed = true; lifetime.Cancel();
        if (timerTask is not null) await timerTask;
        lifetime.Dispose();
        if (module is not null)
            try { await module.DisposeAsync(); } catch (JSDisconnectedException) { }
    }
    private sealed class BrowserResult
    {
        public string Code { get; set; } = "connection-error";
        public DateTimeOffset? ExpiresAtUtc { get; set; }
        public int RetryAfterSeconds { get; set; }
    }
}
