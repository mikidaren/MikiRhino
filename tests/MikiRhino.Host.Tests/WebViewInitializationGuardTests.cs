using MikiRhino.Plugin.UI;

namespace MikiRhino.Host.Tests
{
    public sealed class WebViewInitializationGuardTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EarlierEtoEventThrowAndAsyncVoidTaskFailureReachNativeFallback(bool eventFailure)
        {
            var dispatcher = new QueuedContext();
            var failed = 0;
            var guard = new WebViewInitializationGuard(dispatcher, () => failed++);
            var previous = SynchronizationContext.Current;
            var handler = guard.Create(() => new Eto.Wpf.Forms.Controls.WebView2Handler(eventFailure));
            Assert.Same(previous, SynchronizationContext.Current);
            dispatcher.Drain();
            Assert.Equal(1, failed);
            Assert.Empty(dispatcher.Unhandled);
            Assert.False(handler.LaterSubscriberRan);
            Assert.Equal(dispatcher.Started, dispatcher.Completed);
            Assert.Same(previous, SynchronizationContext.Current);
        }

        [Fact]
        public void UnrelatedCallbacksAndOtherContextsKeepTheirNormalExceptionBehavior()
        {
            var dispatcher = new QueuedContext();
            var failed = 0;
            var guard = new WebViewInitializationGuard(dispatcher, () => failed++);
            guard.Post(_ => throw new InvalidOperationException("Unrelated UI error"), null);
            dispatcher.Drain();
            Assert.IsType<InvalidOperationException>(Assert.Single(dispatcher.Unhandled));
            Assert.Equal(0, failed);
        }

        [Fact]
        public void DisposedPanelDetachesNotificationButContainsItsPendingInitializer()
        {
            var dispatcher = new QueuedContext();
            var failed = 0;
            var guard = new WebViewInitializationGuard(dispatcher, () => failed++);
            guard.Create(() => new Eto.Wpf.Forms.Controls.WebView2Handler(true));
            guard.Detach();
            dispatcher.Drain();
            Assert.Empty(dispatcher.Unhandled);
            Assert.Equal(0, failed);
        }

        [Fact]
        public void CompletedInitializationDoesNotHideLaterErrorsOfTheSameType()
        {
            var dispatcher = new QueuedContext();
            var guard = new WebViewInitializationGuard(dispatcher, () => throw new InvalidOperationException("Do not report"));
            guard.Complete();
            guard.Post(_ => throw new Eto.Wpf.Forms.Controls.WebView2InitializationException(), null);
            dispatcher.Drain();
            Assert.IsType<Eto.Wpf.Forms.Controls.WebView2InitializationException>(Assert.Single(dispatcher.Unhandled));
        }

        [Fact]
        public void RuntimePreflightUsesHostDetectorAndHandlesMissingRuntimeWithoutConstructingAView()
        {
            Assert.True(WebViewInitializationGuard.RuntimeAvailable(typeof(InstalledRuntime)));
            Assert.False(WebViewInitializationGuard.RuntimeAvailable(typeof(MissingRuntime)));
            Assert.False(WebViewInitializationGuard.RuntimeAvailable(typeof(BrokenRuntime)));
            Assert.False(WebViewInitializationGuard.RuntimeAvailable(null));
        }

        public static class InstalledRuntime { public static bool Detect() => true; }
        public static class MissingRuntime { public static bool Detect() => false; }
        public static class BrokenRuntime { public static bool Detect() => throw new InvalidOperationException("Runtime unavailable"); }

        private sealed class QueuedContext : SynchronizationContext
        {
            private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
            internal List<Exception> Unhandled { get; } = [];
            internal int Started { get; private set; }
            internal int Completed { get; private set; }
            public override void Post(SendOrPostCallback callback, object? state) => _queue.Enqueue((callback, state));
            public override void Send(SendOrPostCallback callback, object? state) => callback(state);
            public override void OperationStarted() => Started++;
            public override void OperationCompleted() => Completed++;
            internal void Drain()
            {
                while (_queue.TryDequeue(out var item))
                    try { item.Callback(item.State); } catch (Exception error) { Unhandled.Add(error); }
            }
        }
    }
}

namespace Eto.Wpf.Forms.Controls
{
    public sealed class WebView2InitializationException : Exception;

    // Mirrors the exact Eto rh8/rh9 constructor -> async void -> Ensure task
    // failure order, including an earlier initialization-event subscriber throw.
    public sealed class WebView2Handler
    {
        public bool LaterSubscriberRan { get; private set; }
        public WebView2Handler(bool eventFailure) => InitializeAsync(eventFailure);
        private async void InitializeAsync(bool eventFailure) => await InitializeCoreAsync(eventFailure);
        private async Task InitializeCoreAsync(bool eventFailure)
        {
            await Task.Yield();
            if (eventFailure)
            {
                Action earlierSubscriber = () => throw new WebView2InitializationException();
                earlierSubscriber();
                LaterSubscriberRan = true;
            }
            throw new System.Runtime.InteropServices.COMException("Core initialization failed");
        }
    }
}
