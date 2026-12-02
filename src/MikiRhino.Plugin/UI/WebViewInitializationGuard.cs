using System.Diagnostics;
using System.Reflection;

namespace MikiRhino.Plugin.UI;

// Eto rh8/rh9 starts async-void InitializeAsync inside the Widget constructor.
// Its first InitializationCompleted subscriber throws on failure before ours runs.
// Both pinned Eto versions use WebView2 SDK 1.0.1938.49: that event invocation is
// inside the EnsureCoreWebView2Async task's try/catch. Its exception consequently
// returns to this constructor-captured context, not a global exception handler.
internal sealed class WebViewInitializationGuard(SynchronizationContext dispatcher, Action failed) : SynchronizationContext
{
    private Action? _failed = failed;
    private bool _completed;
    private bool _reported;
    internal T Create<T>(Func<T> create)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try { return create(); }
        finally { SetSynchronizationContext(previous); }
    }

    public override void Post(SendOrPostCallback callback, object? state) => dispatcher.Post(_ => Invoke(callback, state), null);
    public override void Send(SendOrPostCallback callback, object? state) => dispatcher.Send(_ => Invoke(callback, state), null);
    public override void OperationStarted() => dispatcher.OperationStarted();
    public override void OperationCompleted() => dispatcher.OperationCompleted();
    public override SynchronizationContext CreateCopy() => this;
    internal void Complete() => _completed = true;
    internal void Detach() => _failed = null;

    private void Invoke(SendOrPostCallback callback, object? state)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try { callback(state); }
        catch (Exception error) when (!_completed && IsEtoInitializationFailure(error))
        {
            if (!_reported) { _reported = true; _failed?.Invoke(); }
        }
        finally { SetSynchronizationContext(previous); }
    }

    private static bool IsEtoInitializationFailure(Exception error)
    {
        if (error.GetType().FullName is "Eto.Wpf.Forms.Controls.WebView2InitializationException" or
            "Eto.WinForms.Forms.Controls.WebView2InitializationException") return true;
        // Include failures before the event (for example environment creation),
        // while allowing unrelated callbacks on this context to propagate normally.
        return new StackTrace(error).GetFrames().Any(frame =>
        {
            var method = frame.GetMethod();
            var owner = method?.DeclaringType?.FullName ?? "";
            return (owner.StartsWith("Eto.Wpf.Forms.Controls.WebView2Handler+<", StringComparison.Ordinal) ||
                owner.StartsWith("Eto.WinForms.Forms.Controls.WebView2Handler+<", StringComparison.Ordinal)) &&
                (owner.Contains("<InitializeAsync>", StringComparison.Ordinal) || owner.Contains("<OnInitializeWebView2Async>", StringComparison.Ordinal));
        });
    }

    internal static bool RuntimeAvailable(Type? hostLoader)
    {
        // Use exactly the installed host's public detector. This preserves its
        // runtime/environment resolution and avoids entering Eto's modal installer.
        try { return hostLoader?.GetMethod("Detect", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)?.Invoke(null, null) is true; }
        catch (Exception) { return false; }
    }
}
