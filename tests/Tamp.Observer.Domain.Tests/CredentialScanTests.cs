using System.Diagnostics;
using System.Text;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// TOBS-213: the opt-in credential scan masks credential-shaped substrings of free text and keeps the text around them;
/// it is off unless turned on, leaves ordinary text (ids, hashes, base64 data) alone, and stays linear on hostile
/// input. Fast lane.
/// </summary>
public sealed class CredentialScanTests
{
    private const string M = AttributeRedaction.NotCaptured;

    // A real-shaped HS256 token (header {"alg":"HS256","typ":"JWT"}).
    private const string Jwt =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";

    private static readonly CredentialScan On = new(enabled: true);

    private static string Mask(string value) => Mask(On, value, out _, out _);

    private static string Mask(CredentialScan scan, string value, out int masked, out int unscanned)
    {
        masked = 0;
        unscanned = 0;
        return scan.Mask(value, ref masked, ref unscanned);
    }

    // ----- Off by default -----

    [Fact]
    public void The_scan_is_off_when_nothing_turns_it_on()
    {
        var scan = CredentialScan.FromEnvironment(_ => null);

        Assert.False(scan.Enabled);
        Assert.Equal(CredentialScan.DefaultMaxChars, scan.MaxChars);
        var body = $"login ok, token {Jwt}, password=hunter2";
        Assert.Same(body, Mask(scan, body, out var masked, out _));
        Assert.Equal(0, masked);
        Assert.False(CredentialScan.Off.Enabled);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData(" ON ")]
    [InlineData("yes")]
    public void The_setting_turns_it_on(string value) =>
        Assert.True(CredentialScan.FromEnvironment(k => k == CredentialScan.EnabledKey ? value : null).Enabled);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("Off")]
    [InlineData("no")]
    public void The_setting_leaves_it_off(string value) =>
        Assert.False(CredentialScan.FromEnvironment(k => k == CredentialScan.EnabledKey ? value : null).Enabled);

    [Theory]
    [InlineData(CredentialScan.EnabledKey, "enabled")]
    [InlineData(CredentialScan.MaxCharsKey, "lots")]
    [InlineData(CredentialScan.MaxCharsKey, "1023")]
    [InlineData(CredentialScan.MaxCharsKey, "16777217")]
    [InlineData(CredentialScan.MaxCharsKey, "-5")]
    public void A_setting_that_does_not_read_fails_naming_it(string key, string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => CredentialScan.FromEnvironment(k => k == key ? value : k == CredentialScan.EnabledKey ? "1" : null));
        Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void The_cap_is_read()
    {
        var scan = CredentialScan.FromEnvironment(k => k switch
        {
            CredentialScan.EnabledKey => "1",
            CredentialScan.MaxCharsKey => "4096",
            _ => null,
        });
        Assert.Equal(4096, scan.MaxChars);
    }

    // ----- Each pattern -----

    [Fact]
    public void A_jwt_is_masked_and_the_text_around_it_kept()
    {
        var after = Mask(On, $"login ok, session {Jwt} issued", out var masked, out _);

        Assert.Equal($"login ok, session {M} issued", after);
        Assert.Equal(1, masked);
    }

    [Fact]
    public void An_unsigned_jwt_is_masked_too() =>
        Assert.Equal($"t={M};", Mask("t=eyJhbGciOiJub25lIn0.eyJzdWIiOiJ4In0.;"));

    [Theory]
    [InlineData("Authorization: Bearer abc123def456", "Authorization: Bearer " + M)]
    [InlineData("proxy-authorization=Basic dXNlcjpwYXNz", "proxy-authorization=Basic " + M)]
    [InlineData("header Authorization:basic dXNlcjpwYXNz sent", "header Authorization:basic " + M + " sent")]
    [InlineData("{\"Authorization\":\"Bearer abc.def\"}", "{\"Authorization\":\"" + M + "\"}")]
    public void An_authorization_value_is_masked_and_its_scheme_kept_when_bare(string text, string expected) =>
        Assert.Equal(expected, Mask(text));

    [Fact]
    public void A_standalone_bearer_token_is_masked() =>
        Assert.Equal($"retrying with Bearer {M} upstream",
            Mask("retrying with Bearer 9f8e7d6c5b4a39281706f5e4d3c2b1a0 upstream"));

    [Theory]
    [InlineData("the bearer of bad news")]
    [InlineData("Bearer Instrumentalities")]
    [InlineData("bearer short1")]
    public void Bearer_in_prose_is_kept(string text) => Assert.Same(text, Mask(text));

    [Theory]
    [InlineData("connecting with password=hunter2 to db", "connecting with password=" + M + " to db")]
    [InlineData("db_password: s3cret, retrying", "db_password: " + M + ", retrying")]
    [InlineData("{\"client_secret\":\"abc def\",\"user\":\"bob\"}", "{\"client_secret\":\"" + M + "\",\"user\":\"bob\"}")]
    [InlineData("{\\\"api_key\\\":\\\"k-123\\\"}", "{\\\"api_key\\\":\\\"" + M + "\\\"}")]
    [InlineData("x-api-key = 'abc def'", "x-api-key = '" + M + "'")]
    [InlineData("callback?access_token=abc&state=xyz", "callback?access_token=" + M + "&state=xyz")]
    [InlineData("refreshToken=r1==", "refreshToken=" + M)]
    [InlineData("note:password=abc", "note:password=" + M)]
    [InlineData("Cookie: sid=abc; theme=dark", "Cookie: " + M + "; theme=dark")]
    public void The_value_of_a_sensitive_key_is_masked(string text, string expected) =>
        Assert.Equal(expected, Mask(text));

    [Theory]
    [InlineData("gen_ai.usage.input_tokens=512 llm.token_count.prompt: 20")]
    [InlineData("user=bob role=admin status: ok")]
    [InlineData("password=")]
    [InlineData("password: \"unterminated")]
    public void The_value_of_a_key_that_is_not_sensitive_is_kept(string text) => Assert.Same(text, Mask(text));

    [Theory]
    [InlineData("uploading with AKIAIOSFODNN7EXAMPLE now", "uploading with " + M + " now")]
    [InlineData("sts:ASIAY34FZKBOKMUTVV7A.", "sts:" + M + ".")]
    public void An_aws_access_key_id_is_masked(string text, string expected) => Assert.Equal(expected, Mask(text));

    [Theory]
    [InlineData("XAKIAIOSFODNN7EXAMPLE")]
    [InlineData("AKIAIOSFODNN7EXAMPL")]
    [InlineData("akiaiosfodnn7example")]
    public void Akia_that_is_not_a_key_id_is_kept(string text) => Assert.Same(text, Mask(text));

    [Fact]
    public void A_private_key_block_is_masked_whole()
    {
        var text = "loaded key:\n-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA1x2y3z\nAbCdEf0123+/==\n"
            + "-----END RSA PRIVATE KEY-----\nthen started";

        Assert.Equal($"loaded key:\n{M}\nthen started", Mask(text));
    }

    [Fact]
    public void An_encrypted_legacy_key_and_an_escaped_one_are_masked_whole()
    {
        var legacy = "-----BEGIN EC PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-128-CBC,0A1B\n\nMHcCAQEE\n"
            + "-----END EC PRIVATE KEY-----";
        var escaped = "{\"key\":\"-----BEGIN PRIVATE KEY-----\\nMIIEvQIBADANBg\\n-----END PRIVATE KEY-----\\n\"}";

        Assert.Equal(M, Mask(legacy));
        Assert.Equal("{\"key\":\"" + M + "\\n\"}", Mask(escaped));
    }

    [Fact]
    public void Two_blocks_are_masked_apart_and_an_unterminated_one_through_its_body()
    {
        var two = "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY----- and -----BEGIN OPENSSH PRIVATE KEY-----\nBBBB\n"
            + "-----END OPENSSH PRIVATE KEY-----";
        var cut = "dump: -----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBg\nkqhkiG9w0BAQEF (truncated)";

        Assert.Equal($"{M} and {M}", Mask(two));
        Assert.Equal($"dump: {M}(truncated)", Mask(cut));
    }

    [Fact]
    public void A_public_key_or_certificate_is_kept()
    {
        var text = "-----BEGIN PUBLIC KEY-----\nMFkwEwYH\n-----END PUBLIC KEY-----";
        Assert.Same(text, Mask(text));
    }

    [Theory]
    [InlineData("dsn postgres://app:s3cr3t@db:5432/app ok", "dsn postgres://" + M + "@db:5432/app ok")]
    [InlineData("redis://:pw@cache:6379", "redis://" + M + "@cache:6379")]
    [InlineData("https://u:p@ss@host/x", "https://" + M + "@host/x")]
    public void The_credentials_of_a_url_are_masked(string text, string expected) => Assert.Equal(expected, Mask(text));

    [Theory]
    [InlineData("https://user@host/path")]
    [InlineData("https://example.com/a@b")]
    [InlineData("see https://example.com:8443/x?y=1")]
    public void A_url_without_a_password_is_kept(string text) => Assert.Same(text, Mask(text));

    // ----- No false positives on ordinary text -----

    [Theory]
    [InlineData("request 3f2504e0-4f89-11d3-9a0c-0305e82c3301 completed in 35 ms")]
    [InlineData("artifact sha256 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08 verified")]
    [InlineData("deployed commit 1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b to prod")]
    [InlineData("GET /api/orders?page=2&size=50 200 in 35ms")]
    [InlineData("Retrying in 5s: attempt=3 of 5, last error: timeout")]
    [InlineData("user 42 logged in from 10.0.0.7 at 12:30:45")]
    [InlineData("Token bucket refilled; 12 tokens available")]
    public void Ordinary_text_is_kept(string text) => Assert.Same(text, Mask(text));

    [Fact]
    public void Base64_image_data_is_kept()
    {
        // Random bytes as a data URL: base64 has no '.' (so no JWT), and no sensitive key or other shape applies.
        var bytes = new byte[48 * 1024];
        new Random(213).NextBytes(bytes);
        var data = "data:image/png;base64," + Convert.ToBase64String(bytes);

        Assert.Same(data, Mask(data));
    }

    // ----- Marking, overlap, idempotence and the cap -----

    [Fact]
    public void Overlapping_finds_are_one_mask()
    {
        var after = Mask(On, $"token={Jwt} and AKIAIOSFODNN7EXAMPLE", out var masked, out _);

        Assert.Equal($"token={M} and {M}", after);
        Assert.Equal(2, masked);
    }

    [Fact]
    public void Masked_text_is_not_masked_again()
    {
        var once = Mask($"password=x \"secret\":\"y\" postgres://a:b@h Bearer 9f8e7d6c5b4a39281706f5e4d3c2b1a0 {Jwt}");

        Assert.Same(once, Mask(On, once, out var masked, out _));
        Assert.Equal(0, masked);
    }

    [Fact]
    public void Only_the_first_max_chars_are_scanned_and_the_rest_is_counted()
    {
        var scan = new CredentialScan(enabled: true, maxChars: CredentialScan.MinMaxChars);
        var head = $"a {Jwt} ";
        var pad = new string('x', CredentialScan.MinMaxChars - head.Length);
        var tail = $" b {Jwt}";
        var value = head + pad + tail;

        var after = Mask(scan, value, out var masked, out var unscanned);

        Assert.Equal($"a {M} " + pad + tail, after);
        Assert.Equal(1, masked);
        Assert.Equal(tail.Length, unscanned);
    }

    [Fact]
    public void The_cap_never_splits_a_surrogate_pair()
    {
        var scan = new CredentialScan(enabled: true, maxChars: CredentialScan.MinMaxChars);
        var value = new string('x', CredentialScan.MinMaxChars - 1) + "\U0001F600" + "y";

        Mask(scan, value, out _, out var unscanned);

        Assert.Equal(3, unscanned); // the pair and "y"
    }

    // ----- Hostile input stays linear -----

    // Built in the test from its name, so the test case carries a name and not a megabyte of data.
    private static readonly Dictionary<string, Func<string>> Hostile = new()
    {
        ["no separators"] = () => new string('a', 1_000_000) + "password",
        ["repeated sensitive keys"] = () => Repeat("password=", 1_000_000),
        ["repeated open quotes"] = () => Repeat("secret=\"", 1_000_000),
        ["repeated escaped quotes"] = () => Repeat("token:\\\"", 1_000_000),
        ["repeated pem headers"] = () => Repeat("-----BEGIN PRIVATE KEY-----", 1_000_000),
        ["pem header then a long body"] = () => "-----BEGIN PRIVATE KEY-----" + Repeat("QUJD\n", 1_000_000),
        ["repeated url prefixes"] = () => Repeat("a://b:", 1_000_000),
        ["url then no at"] = () => "a://b:" + new string('c', 1_000_000),
        ["repeated jwt headers"] = () => Repeat("eyJ", 1_000_000),
        ["jwt segments with no end"] = () => "eyJ" + Repeat("abcdefgh.", 1_000_000),
        ["repeated bearer"] = () => Repeat("bearer ", 1_000_000),
        ["repeated akia"] = () => Repeat("AKIA", 1_000_000),
        ["everything at once"] = () => Repeat("password=\"Bearer eyJ a://b: AKIA -----BEGIN PRIVATE KEY-----", 1_000_000),
    };

    public static TheoryData<string> HostileNames => [.. Hostile.Keys];

    [Theory]
    [MemberData(nameof(HostileNames))]
    public void Hostile_input_is_scanned_in_linear_time(string name)
    {
        var value = Hostile[name]();
        Mask(value); // the engine builds its automata lazily: the first pass is not the one measured
        var clock = Stopwatch.StartNew();
        Mask(value);
        clock.Stop();

        // A quadratic pass over a megabyte takes minutes; a linear one takes milliseconds. The bound is loose so a slow
        // CI runner cannot fail it, and tight enough that a quadratic regression cannot pass it.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{name}: {clock.Elapsed.TotalMilliseconds:F0} ms");
    }

    private static string Repeat(string unit, int chars)
    {
        var sb = new StringBuilder(chars + unit.Length);
        while (sb.Length < chars)
            sb.Append(unit);
        return sb.ToString();
    }
}
