using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed class MarkupModelingSessionTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==";
    private static readonly DocumentSnapshot Snapshot = new(42, "Site.3dm", "Meters", .001, "Perspective", 1, 0);
    private static readonly ProviderEndpointConfig Endpoint = new(ProviderKind.OpenAiCompatible, "https://example.test/v1", "vision");

    [Fact]
    public async Task AnnotatedImageAndCameraReachTheActualProviderAsMultimodalUserContent()
    {
        var provider = new CaptureProvider();
        var session = Create(provider);
        var result = await session.RunAsync("Move this wall", Endpoint, Snapshot,
            new(ArchitecturalMode: false), markup: new(ViewportMarkupAttachment.PngPrefix + Png, "eye=[1,2,3]; target=[0,0,0]", "red arrow"));
        Assert.Equal("completed", result.Outcome);
        var message = Assert.Single(Assert.Single(provider.Requests).Messages, item => item.Role == ChatRole.User);
        Assert.Equal(new ImageDataPart("image/png", Png), Assert.Single(message.Content.OfType<ImageDataPart>()));
        Assert.Contains(message.Content.OfType<TextPart>(), item => item.Text.Contains("red arrow", StringComparison.Ordinal));
        Assert.Contains(message.Content.OfType<TextPart>(), item => item.Text.Contains("eye=[1,2,3]", StringComparison.Ordinal));
        Assert.DoesNotContain(Png, session.Workflow.Goal);
        Assert.DoesNotContain("private-key", JsonSerializer.Serialize(provider.Requests));
    }

    [Fact]
    public async Task InvalidImageIsRejectedBeforeHistorySecretLookupOrNetwork()
    {
        var provider = new CaptureProvider(); var secrets = new Secrets();
        var session = Create(provider, secrets);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.RunAsync("x", Endpoint, Snapshot,
            markup: new("data:image/svg+xml;base64,PHN2Zy8+")));
        Assert.Empty(session.History);
        Assert.Empty(provider.Requests);
        Assert.Equal(0, secrets.Reads);
    }

    [Fact]
    public async Task EndpointDenialDoesNotTransmitOrRetainNewAttachment()
    {
        var provider = new CaptureProvider();
        var session = Create(provider);
        await session.RunAsync("Hello", Endpoint, Snapshot, new(ArchitecturalMode: false));
        var result = await session.RunAsync("Second", new(ProviderKind.OpenAiCompatible, "https://other.example/v1", "vision"), Snapshot,
            new(ArchitecturalMode: false), markup: new(ViewportMarkupAttachment.PngPrefix + Png));
        Assert.Equal("declined", result.Outcome);
        Assert.Single(provider.Requests);
        Assert.Empty(session.History.SelectMany(message => message.Content).OfType<ImageDataPart>());
    }

    private static ModelingSession Create(CaptureProvider provider, Secrets? secrets = null) => new(provider, secrets ?? new(), new NoTools(),
        new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => Task.FromResult(false)));
    private sealed class NoTools : IToolRegistry
    {
        public IReadOnlyList<ToolDescriptor> ListTools() => [];
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context) => throw new InvalidOperationException();
    }
    private sealed class Secrets : ISecretStore
    {
        public int Reads { get; private set; }
        public Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default) { Reads++; return Task.FromResult<string?>("private-key"); }
        public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class CaptureProvider : IModelProvider
    {
        public ProviderKind Kind => ProviderKind.OpenAiCompatible;
        public List<ChatCompletionRequest> Requests { get; } = [];
        public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModelDescriptor>>([]);
        public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey,
            ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(request); await Task.Yield(); cancellationToken.ThrowIfCancellationRequested();
            yield return new TextDelta("Reviewed."); yield return new CompletedReason("stop");
        }
    }
}
