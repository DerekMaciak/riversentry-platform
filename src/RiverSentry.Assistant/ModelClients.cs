using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Foundry;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;

namespace RiverSentry.Assistant;

public interface IModelClients
{
    IChatClient Create();
}

/// <summary>The model named by configuration, reached with the service's managed identity. No keys.</summary>
public sealed class ConfiguredModel(AssistantOptions options) : IModelClients
{
    private readonly Lazy<IChatClient> _client = new(() => Build(options));

    public IChatClient Create() => _client.Value;

    private static IChatClient Build(AssistantOptions options) => options.Provider switch
    {
        AssistantOptions.AzureOpenAi => new OpenAIClient(
                new BearerTokenPolicy(new DefaultAzureCredential(), "https://ai.azure.com/.default"),
                new OpenAIClientOptions { Endpoint = new Uri(new Uri(options.Endpoint), "/openai/v1/") })
            .GetChatClient(options.Deployment).AsIChatClient(),
        AssistantOptions.AnthropicFoundry => new AnthropicFoundryClient(
                new AnthropicFoundryIdentityTokenCredentials(
                    new DefaultAzureCredential(), options.Endpoint, ["https://ai.azure.com/.default"]))
            .AsIChatClient(options.Deployment, 4000),
        AssistantOptions.StandIn => new StandInModel(),
        _ => throw new InvalidOperationException("No model is configured.")
    };
}

/// <summary>
/// Not an AI. For development and tests: it searches help and repeats what it finds. "/tool name {json}" makes it
/// call that tool, so confirmation cards can be tried without a model.
/// </summary>
public sealed class StandInModel : IChatClient
{
    public const string Label = "Stand-in model, not an AI. ";

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var last = list[^1];
        if (last.Contents.OfType<FunctionResultContent>().FirstOrDefault() is { } result)
            return Say(Label + "The tool answered: " + Short(result.Result?.ToString()));

        var question = last.Text;
        var (tool, arguments) = ("search_help", new Dictionary<string, object?> { ["query"] = question });
        if (question.StartsWith("/tool ", StringComparison.Ordinal))
        {
            var parts = question.Split(' ', 3);
            tool = parts[1];
            arguments = parts.Length < 3 ? []
                : JsonSerializer.Deserialize<Dictionary<string, object?>>(parts[2]) ?? [];
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [new FunctionCallContent(Guid.NewGuid().ToString("N"), tool, arguments)])));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates()) yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static Task<ChatResponse> Say(string text) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

    private static string Short(string? text) => text is null ? "nothing" : text.Length > 600 ? text[..600] : text;
}
