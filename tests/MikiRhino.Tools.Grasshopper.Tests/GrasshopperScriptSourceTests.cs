using MikiRhino.Plugin.Host;

namespace MikiRhino.Tools.Grasshopper.Tests
{
    /// <summary>Fakes model the documented public scripting surfaces, not a running Rhino/GH host.</summary>
    public sealed class GrasshopperScriptSourceTests
    {
        [Fact]
        public void ReadsAndWritesLegacyPythonEmbeddedCodeOnly()
        {
            var component = new GhPython.Component.ScriptingAncestorComponent { Code = "a = 1" };
            var source = GrasshopperScriptSource.Open(component);
            Assert.Equal("a = 1", source.Code);
            var oldHash = source.SourceHash;
            source.WritePrepared(source.Prepare("a = 2"));
            Assert.Equal("a = 2", component.Code);
            Assert.NotEqual(oldHash, source.SourceHash);
            component.HiddenCodeInput = false;
            Assert.Equal("gh.script.unsupported", Assert.Throws<InvalidOperationException>(() => GrasshopperScriptSource.Open(component)).Data["i18nKey"]);
        }

        [Fact]
        public void PreservesLegacyCsharpAuxiliarySectionsAndIncludesThemInTheHash()
        {
            var component = new ScriptComponents.Component_CSNET_Script();
            var source = GrasshopperScriptSource.Open(component);
            var hash = source.SourceHash;
            component.ScriptSource.AdditionalCode = "int helper = 2;";
            Assert.NotEqual(hash, source.SourceHash);
            source.WritePrepared(source.Prepare("A = 3;"));
            Assert.Equal("A = 3;", component.ScriptSource.ScriptCode);
            Assert.Equal("int helper = 2;", source.AdditionalCode);
            Assert.Equal("using System;", source.UsingCode);
        }

        [Fact]
        public void PreservesModernCsharpLanguageThroughThePublicSourceApi()
        {
            var component = new RhinoCodePluginGH.Components.CSharpComponent();
            component.SetSource("A = 1;");
            var source = GrasshopperScriptSource.Open(component);
            var prepared = source.Prepare("A = 2;");
            Assert.Equal("// #! csharp\nA = 2;", prepared);
            Assert.Equal("A = 1;", source.Code); // Preparing never writes or runs a script.
            source.WritePrepared(prepared);
            Assert.Equal(prepared, source.Code);
            Assert.Equal("gh.script.language", Assert.Throws<InvalidOperationException>(() => source.Prepare("#! python 3\na = 2")).Data["i18nKey"]);
        }

        [Fact]
        public void RequiresAnExplicitLanguageForUnknownUnifiedScriptsAndPreservesExistingDirective()
        {
            var component = new RhinoCodePluginGH.Components.ScriptComponent();
            var source = GrasshopperScriptSource.Open(component);
            Assert.Throws<InvalidOperationException>(() => source.Prepare("a = 1"));
            source.WritePrepared(source.Prepare("#! python 3\na = 1"));
            Assert.Equal("#! python 3\na = 2", source.Prepare("a = 2"));
            Assert.Throws<InvalidOperationException>(() => source.Prepare("#! python 2\na = 2"));
        }

        [Fact]
        public void RejectsUnsupportedObjectsFalseGettersAndUnsafeSourceLengths()
        {
            Assert.Throws<InvalidOperationException>(() => GrasshopperScriptSource.Open(new { Code = "a = 1" }));
            var component = new RhinoCodePluginGH.Components.ScriptComponent { CanRead = false };
            var source = GrasshopperScriptSource.Open(component);
            Assert.Throws<InvalidOperationException>(() => source.Code);
            component.CanRead = true;
            Assert.Throws<InvalidOperationException>(() => source.Prepare(new string('x', 262145)));
            Assert.Throws<InvalidOperationException>(() => source.Prepare("a\0b"));
        }

        [Fact]
        public void FreshPython3MayStartWithNoReadableSourceButMustReadBackAfterWriting()
        {
            var component = new RhinoCodePluginGH.Components.Python3Component { CanRead = false };
            var source = GrasshopperScriptSource.Open(component, newPython3: true);
            Assert.Equal("", source.Code);
            var prepared = source.Prepare("a = 1");
            Assert.Equal("#! python 3\na = 1", prepared);
            source.WritePrepared(prepared);
            component.CanRead = true;
            Assert.Equal(prepared, source.Code);
            component.CanRead = false;
            Assert.Throws<InvalidOperationException>(() => GrasshopperScriptSource.Open(component).Code);
        }

        [Fact]
        public void RecognizesUnifiedRhinoCodeScriptByItsWritablePublicInterface()
        {
            var component = new RhinoCodePluginGH.Unified.Component();
            var source = GrasshopperScriptSource.Open(component, newPython3: true);
            Assert.Equal("", source.Code);
            source.WritePrepared(source.Prepare("a = 2"));
            Assert.Equal("#! python 3\na = 2", source.Code);
        }

        [Fact]
        public void BoundsSourceReadsAndAuxiliaryCodeBeforeHashingOrReturningThem()
        {
            var python = new GhPython.Component.ScriptingAncestorComponent { Code = new string('x', 262145) };
            Assert.Equal("gh.graphTooLarge", Assert.Throws<InvalidOperationException>(() => GrasshopperScriptSource.Open(python).Code).Data["i18nKey"]);
            var csharp = new ScriptComponents.Component_CSNET_Script();
            csharp.ScriptSource.AdditionalCode = new string('x', 262145);
            Assert.Equal("gh.graphTooLarge", Assert.Throws<InvalidOperationException>(() => GrasshopperScriptSource.Open(csharp).SourceHash).Data["i18nKey"]);
        }
    }
}

namespace GhPython.Component
{
    public class ScriptingAncestorComponent
    {
        public string Code { get; set; } = "";
        public bool HiddenCodeInput { get; set; } = true;
    }
}

namespace ScriptComponents
{
    public class Component_CSNET_Script
    {
        public Source ScriptSource { get; } = new();
        public sealed class Source
        {
            public string ScriptCode { get; set; } = "A = 1;";
            public string AdditionalCode { get; set; } = "int helper = 1;";
            public string UsingCode { get; set; } = "using System;";
        }
    }
}

namespace RhinoCodePluginGH.Components
{
    public class ScriptComponent
    {
        private string _source = "";
        public bool CanRead { get; set; } = true;
        public bool TryGetSource(out string source) { source = _source; return CanRead; }
        public void SetSource(string source) => _source = source;
    }
    public sealed class CSharpComponent : ScriptComponent;
    public sealed class Python3Component : ScriptComponent;
}

namespace RhinoCodePluginGH.Unified
{
    public interface IScriptComponent { string Text { get; set; } }
    public sealed class Component : IScriptComponent
    {
        string IScriptComponent.Text { get; set; } = "";
    }
}
