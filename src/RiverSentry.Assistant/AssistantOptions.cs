namespace RiverSentry.Assistant;

/// <summary>Settings under "Assistant". With any of them missing the assistant is off.</summary>
public sealed class AssistantOptions
{
    public const string Section = "Assistant";
    public const string AzureOpenAi = "AzureOpenAI";
    public const string AnthropicFoundry = "AnthropicFoundry";
    public const string StandIn = "StandIn";

    /// <summary>The platform API. The user's token is sent here and nowhere else.</summary>
    public string PlatformUrl { get; set; } = "";
    public string Provider { get; set; } = "";
    /// <summary>Azure OpenAI: the resource's address. Anthropic on Foundry: the resource's name.</summary>
    public string Endpoint { get; set; } = "";
    public string Deployment { get; set; } = "";
    /// <summary>The conversation and action store; empty for a file in the application's data folder.</summary>
    public string DatabasePath { get; set; } = "";
    public int PerMinute { get; set; } = 6;
    public int PerDay { get; set; } = 100;
    public int RetentionDays { get; set; } = 30;
    public int ActionMinutes { get; set; } = 5;

    public bool UsesStandIn => Provider == StandIn;

    /// <summary>The stand-in is for development and tests only: a deployed site never pretends.</summary>
    public bool Available(IHostEnvironment environment) =>
        Uri.TryCreate(PlatformUrl, UriKind.Absolute, out _) && Provider switch
        {
            AzureOpenAi or AnthropicFoundry => Endpoint.Length > 0 && Deployment.Length > 0,
            StandIn => environment.IsDevelopment() || environment.IsEnvironment("Testing"),
            _ => false
        };
}
