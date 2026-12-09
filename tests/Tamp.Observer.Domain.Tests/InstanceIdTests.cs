using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>An agent that sends no usable <c>service.instance.id</c> lands in the synthetic unknown-instance bucket,
/// whether the attribute is absent, empty or blank (TOBS-137).</summary>
public sealed class InstanceIdTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\n")]
    public void A_missing_or_blank_instance_is_the_unknown_instance(string? raw) =>
        Assert.Equal(Synthetic.UnknownInstance, InstanceId.ValueOrUnknown(raw));

    [Theory]
    [InlineData("pod-7f9c")]
    [InlineData("host-1:8080")]
    public void A_named_instance_is_kept_as_sent(string raw) =>
        Assert.Equal(raw, InstanceId.ValueOrUnknown(raw));
}
