using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Xunit;

namespace Tamp.Observer.Connector.Blazor.Tests;

/// <summary>
/// <see cref="TampObserverCapture"/>: statically rendered, it writes the config the JS initializer starts from;
/// interactive, it starts capture through the module; unconfigured or unregistered, it does neither.
/// </summary>
public sealed class CaptureComponentTests
{
    private const string Session = "6f1c2a0e-1111-4c4c-9a9a-0123456789ab";

    private static ServiceProvider Services(Action<TampObserverBlazorOptions>? configure, bool register = true)
    {
        var services = new ServiceCollection();
        if (register)
            services.AddTampObserverBlazor(TestConfig.Empty, configure);
        return services.BuildServiceProvider();
    }

    private static void Configured(TampObserverBlazorOptions o)
    {
        o.ProjectKey = "blazor";
        o.IngestEndpoint = "https://observer.example/";
        o.DeploymentEnvironment = "test";
    }

    private static async Task<string> RenderAsync(IServiceProvider services)
    {
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<TampObserverCapture>()).ToHtmlString());
    }

    [Fact]
    public async Task Configured_it_renders_the_config_for_the_js_initializer()
    {
        await using var services = Services(Configured);

        var html = await RenderAsync(services);

        const string open = "<script type=\"application/json\" id=\"tamp-observer-config\">";
        Assert.StartsWith(open, html);
        Assert.EndsWith("</script>", html);
        using var doc = JsonDocument.Parse(html[open.Length..^"</script>".Length]);
        Assert.Equal("blazor", doc.RootElement.GetProperty("projectKey").GetString());
        Assert.Equal("https://observer.example", doc.RootElement.GetProperty("endpoint").GetString());
        Assert.Equal("test", doc.RootElement.GetProperty("environment").GetString());
    }

    [Fact]
    public async Task Unconfigured_it_renders_nothing()
    {
        await using var services = Services(null);

        Assert.Equal("", await RenderAsync(services));
    }

    [Fact]
    public async Task Unregistered_it_renders_nothing()
    {
        await using var services = Services(null, register: false);

        Assert.Equal("", await RenderAsync(services));
    }

    private static TampObserverCapture Component(IServiceProvider services)
    {
        var component = new TampObserverCapture();
        typeof(TampObserverCapture).GetProperty("Services", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(component, services);
        return component;
    }

    [Fact]
    public async Task Interactive_it_starts_capture_through_the_module_and_remembers_the_session()
    {
        await using var services = Services(Configured);
        await using var scope = services.CreateAsyncScope();
        var js = new FakeJsRuntime();
        var module = new FakeModule(js);
        js.Respond = (id, _) => id switch
        {
            "import" => module,
            "module.start" => Session,
            _ => throw new InvalidOperationException(id),
        };

        await Component(scope.ServiceProvider).StartAsync(js);

        Assert.Equal(["import", "module.start"], js.Calls.Select(c => c.Identifier));
        Assert.Equal($"[\"{TampObserverCapture.ModulePath}\"]", js.Calls[0].ArgsJson);
        using var args = JsonDocument.Parse(js.Calls[1].ArgsJson);
        Assert.Equal("blazor", args.RootElement[0].GetProperty("projectKey").GetString());
        Assert.True(module.Disposed);

        // The session service in the same scope now answers without asking the browser again.
        js.Respond = (_, _) => throw new InvalidOperationException("should not be asked");
        Assert.Equal(Session, await scope.ServiceProvider.GetRequiredService<TampObserverSession>().GetSessionIdAsync());
    }

    [Fact]
    public async Task Unconfigured_it_makes_no_interop_call()
    {
        await using var services = Services(null);
        var js = new FakeJsRuntime();

        await Component(services).StartAsync(js);

        Assert.Empty(js.Calls);
    }

    [Theory]
    [InlineData("import")]
    [InlineData("module.start")]
    public async Task A_failing_module_never_throws_into_the_app(string failingCall)
    {
        await using var services = Services(Configured);
        var js = new FakeJsRuntime();
        var module = new FakeModule(js);
        js.Respond = (id, _) => id == failingCall ? throw new JSException("boom") : id == "import" ? module : null;

        await Component(services).StartAsync(js);

        Assert.Equal(failingCall == "module.start", module.Disposed);
    }

    [Fact]
    public async Task The_first_render_starts_capture_and_later_renders_do_not()
    {
        var js = new FakeJsRuntime();
        var module = new FakeModule(js);
        js.Respond = (id, _) => id == "import" ? module : Session;
        var collection = new ServiceCollection();
        collection.AddTampObserverBlazor(TestConfig.Empty, Configured);
        collection.AddSingleton<IJSRuntime>(js);
        await using var services = collection.BuildServiceProvider();
        var component = Component(services);
        var afterRender = typeof(TampObserverCapture).GetMethod("OnAfterRenderAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        await (Task)afterRender.Invoke(component, [false])!;
        Assert.Empty(js.Calls);
        await (Task)afterRender.Invoke(component, [true])!;
        Assert.Equal(2, js.Calls.Count);
    }
}
