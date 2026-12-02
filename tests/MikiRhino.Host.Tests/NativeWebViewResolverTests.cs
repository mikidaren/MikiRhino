using MikiRhino.Plugin.UI;

namespace MikiRhino.Host.Tests
{
    public sealed class NativeWebViewResolverTests
    {
        [Fact]
        public void FindsDirectAndNestedPublicWpfWebViewControls()
        {
            var native = new Microsoft.Web.WebView2.Wpf.WebView2();
            Assert.Same(native, NativeWebViewResolver.Find(native));
            var wrapper = new System.Windows.Controls.Decorator
            {
                Child = new System.Windows.Controls.ContentControl { Content = native }
            };
            Assert.Same(native, NativeWebViewResolver.Find(wrapper));
        }

        [Fact]
        public void RejectsArbitraryObjectsEmptyWrappersAndCycles()
        {
            Assert.Null(NativeWebViewResolver.Find(null));
            Assert.Null(NativeWebViewResolver.Find(new UnrelatedObject()));
            Assert.Null(NativeWebViewResolver.Find(new System.Windows.Controls.ContentControl()));
            var cycle = new System.Windows.Controls.Decorator();
            cycle.Child = cycle;
            Assert.Null(NativeWebViewResolver.Find(cycle));
        }

        private sealed class UnrelatedObject
        {
            public object Content => throw new InvalidOperationException("Do not inspect arbitrary content properties.");
        }
    }
}

// Stand-ins let the production public-surface resolver run on Linux without loading WPF.
namespace System.Windows.Controls
{
    public class Decorator { public object? Child { get; set; } }
    public class ContentControl { public object? Content { get; set; } }
}
