using Eto.Forms;

namespace MikiRhino.Plugin.UI;

internal static class UiThread
{
    internal static Task Run(Action action) => Run(() => { action(); return true; });

    internal static Task<T> Run<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Application.Instance.AsyncInvoke(() =>
        {
            try { completion.TrySetResult(action()); }
            catch (Exception error) { completion.TrySetException(error); }
        });
        return completion.Task;
    }
}
