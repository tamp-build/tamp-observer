using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Tamp.Observer.Domain;

/// <summary>
/// An SMTP relay as an admin types it: <c>host[:port]</c> (TOBS-148). The host is a DNS name, an IPv4 address,
/// or an IPv6 address in brackets (<c>[::1]:2525</c>); the port is optional, 1 to 65535, and defaults to 25.
/// The one parser shared by the admin API (validation on save) and the channel factory (what actually connects),
/// so the form and the relay connection can never disagree about what a value means.
/// </summary>
public readonly partial record struct SmtpRelayAddress(string Host, int Port)
{
    /// <summary>The port used when the value names none.</summary>
    public const int DefaultPort = 25;

    // RFC 1123 labels: letters, digits and inner hyphens, 1 to 63 characters each; the whole name at most 253.
    [GeneratedRegex(@"^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$")]
    private static partial Regex DnsName();

    [GeneratedRegex(@"^[0-9.]+$")]
    private static partial Regex Numeric();

    [GeneratedRegex(@"^(25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])(\.(25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])){3}$")]
    private static partial Regex Ipv4();

    /// <summary>Parse <paramref name="value"/>. On failure <paramref name="error"/> says why, without echoing it.</summary>
    public static bool TryParse(string? value, out SmtpRelayAddress address, out string? error)
    {
        address = default;
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            error = "Enter a relay host.";
            return false;
        }

        string host;
        string? port = null;
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            if (close < 0)
            {
                error = "An IPv6 address needs a closing bracket, e.g. [::1]:25.";
                return false;
            }
            host = text[1..close];
            var rest = text[(close + 1)..];
            if (rest.Length > 0)
            {
                if (rest[0] != ':')
                {
                    error = "Only a :port may follow a bracketed IPv6 address.";
                    return false;
                }
                port = rest[1..];
            }
            if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6 || host.Contains('%'))
            {
                error = "The bracketed host is not a valid IPv6 address.";
                return false;
            }
        }
        else
        {
            var colon = text.IndexOf(':');
            if (colon >= 0 && text.IndexOf(':', colon + 1) >= 0)
            {
                error = "Put an IPv6 address in brackets, e.g. [::1]:25.";
                return false;
            }
            host = colon >= 0 ? text[..colon] : text;
            port = colon >= 0 ? text[(colon + 1)..] : null;
            if (host.EndsWith('.'))
                host = host[..^1];
            var valid = Numeric().IsMatch(host) ? Ipv4().IsMatch(host) : DnsName().IsMatch(host);
            if (!valid)
            {
                error = "The host is not a valid host name or IP address.";
                return false;
            }
        }

        var portNumber = DefaultPort;
        if (port is not null)
        {
            if (port.Length is 0 or > 5 || !port.All(char.IsAsciiDigit)
                || !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out portNumber)
                || portNumber is < 1 or > 65535)
            {
                error = "The port must be a number from 1 to 65535.";
                return false;
            }
        }

        address = new SmtpRelayAddress(host, portNumber);
        error = null;
        return true;
    }
}
