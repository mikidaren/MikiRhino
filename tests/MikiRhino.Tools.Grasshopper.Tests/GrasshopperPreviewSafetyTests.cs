using MikiRhino.Plugin.Host;

namespace MikiRhino.Tools.Grasshopper.Tests
{
    public sealed class GrasshopperPreviewSafetyTests
    {
        [Fact]
        public void ActiveRecorderIsRejectedBeforeAnyCandidateCanBeEvaluated()
        {
            var recorder = new global::Grasshopper.Kernel.Special.GH_DataRecorder { RecordData = true };
            var failure = Assert.Throws<InvalidOperationException>(() => GrasshopperPreviewSafety.RequireRestorable([recorder], "en"));
            Assert.Equal("gh.unsupportedApi", failure.Data["i18nKey"]);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void LockedOrNonrecordingRecorderCannotClaimPrivateStateRestoration(bool locked, bool recordData) =>
            Assert.Throws<InvalidOperationException>(() => GrasshopperPreviewSafety.RequireRestorable([
                new global::Grasshopper.Kernel.Special.GH_DataRecorder { Locked = locked, RecordData = recordData }
            ], "en"));

        [Fact]
        public void AClusterCannotHideAnUninspectableNestedRecorder()
        {
            var failure = Assert.Throws<InvalidOperationException>(() => GrasshopperPreviewSafety.RequireRestorable([
                new global::Grasshopper.Kernel.Special.GH_Cluster()
            ], "en"));
            Assert.Equal("gh.unsupportedApi", failure.Data["i18nKey"]);
        }

        [Fact]
        public void ARecorderSubclassCannotBypassTheKnownStatefulTypeGuard()
        {
            var recorder = new DerivedRecorder { RecordData = true };
            Assert.Throws<InvalidOperationException>(() => GrasshopperPreviewSafety.RequireRestorable([recorder], "zh-CN"));
        }

        [Fact]
        public void OrdinaryObjectsDoNotNeedRecorderProperties() =>
            GrasshopperPreviewSafety.RequireRestorable([new object()], "en");

        private sealed class DerivedRecorder : global::Grasshopper.Kernel.Special.GH_DataRecorder;
    }
}

// Test doubles expose only the public properties inspected by the production adapter.
namespace Grasshopper.Kernel.Special
{
    public class GH_DataRecorder
    {
        public bool Locked { get; init; }
        public bool RecordData { get; init; }
    }

    public class GH_Cluster;
}
