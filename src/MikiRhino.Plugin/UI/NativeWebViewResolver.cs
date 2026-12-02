namespace MikiRhino.Plugin.UI;

internal static class NativeWebViewResolver
{
    internal static object? Find(object? control)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (control is not null && visited.Count < 16 && visited.Add(control))
        {
            var type = control.GetType();
            if (HasBase(type, "Microsoft.Web.WebView2.Wpf.WebView2") || HasBase(type, "Microsoft.Web.WebView2.WinForms.WebView2")) return control;
            // Do not follow arbitrary objects or private Eto handler fields.
            var child = HasBase(type, "System.Windows.Controls.Decorator") ? "Child" :
                HasBase(type, "System.Windows.Controls.ContentControl") ? "Content" : null;
            if (child is null) return null;
            control = type.GetProperty(child)?.GetValue(control);
        }
        return null;
    }

    private static bool HasBase(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
            if (current.FullName == name) return true;
        return false;
    }
}
