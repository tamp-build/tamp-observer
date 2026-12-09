using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// Privacy gating (TOBS-28): credential-bearing attributes are replaced with the "not captured" sentinel while
/// their key is preserved; correlation/diagnostic attributes are left untouched. Fast lane.
/// </summary>
public sealed class AttributeRedactionTests
{
    [Theory]
    [InlineData("http.request.header.authorization")]
    [InlineData("Authorization")]
    [InlineData("set-cookie")]
    [InlineData("db.password")]
    [InlineData("x-api-key")]
    [InlineData("auth.token")]
    [InlineData("aws.secret")]
    [InlineData("token")]
    [InlineData("access_token")]
    [InlineData("auth_token")]
    [InlineData("id_token")]
    [InlineData("refresh_token")]
    [InlineData("api_token")]
    [InlineData("api-token")]
    [InlineData("apiToken")]
    [InlineData("apitoken")]
    [InlineData("refreshToken")]
    [InlineData("oauth.access_token")]
    [InlineData("http.request.header.x-auth-token")]
    [InlineData("http.request.header.x-csrf-token")]
    [InlineData("X-CSRFToken")]
    [InlineData("github.token.value")]
    public void Sensitive_keys_are_flagged(string key) => Assert.True(AttributeRedaction.IsSensitive(key));

    [Theory]
    [InlineData("tamp.session.id")]
    [InlineData("exception.type")]
    [InlineData("exception.stacktrace")]
    [InlineData("http.route")]
    [InlineData("service.version")]
    // TOBS-180: model usage counters name tokens as a unit, not as a credential.
    [InlineData("gen_ai.usage.input_tokens")]
    [InlineData("gen_ai.usage.output_tokens")]
    [InlineData("llm.usage.total_tokens")]
    [InlineData("gen_ai.request.max_tokens")]
    [InlineData("llm.token_count.prompt")]
    [InlineData("tokenCount")]
    [InlineData("inputTokens")]
    [InlineData("tokenizer.name")]
    public void Benign_keys_are_not_flagged(string key) => Assert.False(AttributeRedaction.IsSensitive(key));

    [Fact]
    public void Redact_replaces_values_but_keeps_keys_and_leaves_others()
    {
        var attrs = new Dictionary<string, string>
        {
            ["authorization"] = "Bearer super-secret",
            ["http.route"] = "/orders/{id}",
            ["tamp.session.id"] = "sess-1",
            ["x-api-key"] = "k-123",
        };

        AttributeRedaction.Redact(attrs);

        Assert.Equal(AttributeRedaction.NotCaptured, attrs["authorization"]);
        Assert.Equal(AttributeRedaction.NotCaptured, attrs["x-api-key"]);
        Assert.Equal("/orders/{id}", attrs["http.route"]);     // untouched
        Assert.Equal("sess-1", attrs["tamp.session.id"]);       // correlation key untouched
        Assert.True(attrs.ContainsKey("authorization"));        // key preserved, not dropped
    }

    [Fact]
    public void Redact_keeps_token_counters_and_gates_tokens()
    {
        var attrs = new Dictionary<string, string>
        {
            ["gen_ai.usage.input_tokens"] = "120",
            ["gen_ai.usage.output_tokens"] = "48",
            ["oauth.refresh_token"] = "rt-abc",
        };

        AttributeRedaction.Redact(attrs);

        Assert.Equal("120", attrs["gen_ai.usage.input_tokens"]);
        Assert.Equal("48", attrs["gen_ai.usage.output_tokens"]);
        Assert.Equal(AttributeRedaction.NotCaptured, attrs["oauth.refresh_token"]);
    }
}
