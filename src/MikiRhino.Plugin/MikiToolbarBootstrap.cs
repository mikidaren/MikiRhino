using MikiRhino.Core.Configuration;
using MikiRhino.Plugin.UI;
using Rhino;

namespace MikiRhino.Plugin;

internal static class MikiToolbarBootstrap
{
    private static readonly Guid ToolbarId = new("ea14d731-d8e3-4e39-92d3-e5f743e4e901");
    private static SettingsStore? _store;
    private static Task<WorkspaceSettings?>? _settingsLoad;
    private static bool _subscribed;
    private static volatile bool _shutdown;
    private static string _locale = "en";

    internal static void Initialize()
    {
        try
        {
            if (_settingsLoad is not null) return;
            var store = _store = CreateStore();
            // OnLoad never waits for settings I/O; native toolbar work waits for Rhino's UI idle.
            _settingsLoad = Task.Run(async () =>
            {
                try { return await store.LoadAsync().ConfigureAwait(false); }
                catch (Exception) { return null; }
            });
            _subscribed = true;
            RhinoApp.Idle += InitializeOnIdle;
        }
        catch (Exception) { Unsubscribe(); ReportFailure(); }
    }

    private static async void InitializeOnIdle(object? sender, EventArgs args)
    {
        try
        {
            if (_shutdown || !_subscribed || _settingsLoad is not { IsCompleted: true } pending) return;
            Unsubscribe();
            // The completed read keeps the native show callback on this idle/UI thread.
            var settings = await pending.ConfigureAwait(false);
            if (_shutdown) return;
            if (settings is null) { ReportFailure(); return; }
            _locale = settings.Locale;
            if (!await ToolbarInitialization.TryInitializeAsync(_store!, settings, TryShowToolbar).ConfigureAwait(false))
                ReportFailure();
        }
        catch (Exception) { ReportFailure(); }
    }

    internal static bool Show()
    {
        try
        {
            if (_shutdown) return false;
            // An explicit command supersedes any first-run attempt still waiting for settings.
            Unsubscribe();
            var store = _store ?? CreateStore();
            if (!TryShowToolbar()) { ReportFailure(); return false; }
            _ = Task.Run(async () =>
            {
                try { await store.MarkToolbarInitializedAsync().ConfigureAwait(false); }
                catch (Exception) { ReportFailure(); }
            });
            return true;
        }
        catch (Exception) { ReportFailure(); return false; }
    }

    private static bool TryShowToolbar()
    {
        var path = Path.Combine(Path.GetDirectoryName(typeof(MikiRhinoPlugin).Assembly.Location)!, "MikiRhino.Plugin.rui");
        var files = RhinoApp.ToolbarFiles;
        var file = files.FindByName("MikiRhino.Plugin", true) ?? files.FindByPath(path)
            ?? (File.Exists(path) ? files.Open(path) : null);
        if (file is null) return false;

        return ToolbarDisplayPolicy.TryShow(
            showGroup: () =>
            {
                var group = file.GetGroup("MikiRhino");
                if (group is null) return null;
                group.Visible = true;
                return group.Visible;
            },
            hasToolbar: () =>
            {
                // Rhino 8 can expose the loaded toolbar without exposing any toolbar groups.
                for (var index = 0; index < file.ToolbarCount; index++)
                {
                    var toolbar = file.GetToolbar(index);
                    if (toolbar is not null && (toolbar.Id == ToolbarId
                        || string.Equals(toolbar.Name, "MikiRhino", StringComparison.Ordinal)))
                        return true;
                }
                return false;
            },
            runScript: (script, echo) => RhinoApp.RunScript(script, echo));
    }

    private static SettingsStore CreateStore() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MikiRhino", "settings.json"));

    internal static void Shutdown()
    {
        _shutdown = true;
        Unsubscribe();
    }

    private static void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        try { RhinoApp.Idle -= InitializeOnIdle; }
        catch (Exception) { /* Toolbar cleanup must not interrupt plug-in shutdown. */ }
    }

    private static void ReportFailure()
    {
        if (_shutdown) return;
        try
        {
            RhinoApp.InvokeOnUiThread((Action)(() =>
            {
                try { if (!_shutdown) RhinoApp.WriteLine(PluginI18n.Text("toolbar.initializeFailed", _locale)); }
                catch (Exception) { /* Reporting is optional during native UI teardown. */ }
            }));
        }
        catch (Exception) { /* A toolbar failure must never prevent Rhino from loading or closing. */ }
    }
}
