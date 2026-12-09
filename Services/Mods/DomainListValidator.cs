using System.Buffers;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace NetFix.Services.Mods;

public static class DomainListValidator
{
    private const string UrlMessage = "Уберите http:// и путь, нужен только домен.";
    private const string PortMessage = "Уберите порт.";
    private const string IpMessage = "Укажите корректный IP-адрес.";
    private const string MaskMessage = "Укажите корректную маску CIDR.";
    private static readonly SearchValues<char> UrlDelimiters = SearchValues.Create("/?#");
    private static readonly SearchValues<char> DomainCharacters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-");
    private static readonly SearchValues<char> Digits = SearchValues.Create("0123456789");
    private static readonly SearchValues<char> Ipv4Characters = SearchValues.Create("0123456789.");

    public static DomainListReport Validate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<DomainListIssue> issues = [];
        List<string> entries = [];
        var firstLines = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(text);
        int lineNumber = 0;

        while (reader.ReadLine() is { } original)
        {
            lineNumber++;
            ReadOnlySpan<char> line = original.AsSpan().Trim();
            if (line.IsEmpty || line[0] == '#' || line.StartsWith("//", StringComparison.Ordinal))
                continue;

            if (ContainsWhitespace(line))
            {
                issues.Add(new(lineNumber, original, "Уберите пробелы внутри строки.", false));
                continue;
            }

            ReadOnlySpan<char> entry = ExtractHost(line, out bool hasUrlParts);
            if (hasUrlParts)
                issues.Add(new(lineNumber, original, UrlMessage, false));

            string? error = GetError(entry);
            if (error is not null)
            {
                issues.Add(new(lineNumber, original, error, false));
                continue;
            }

            string normalized = entry.ToString().ToLowerInvariant();
            if (firstLines.TryGetValue(normalized, out int firstLine))
            {
                issues.Add(new(lineNumber, original, $"Дубликат строки {firstLine}.", true));
                continue;
            }

            firstLines.Add(normalized, lineNumber);
            entries.Add(normalized);
        }

        return new(entries.Count, issues.AsReadOnly(), string.Join('\n', entries));
    }

    private static ReadOnlySpan<char> ExtractHost(ReadOnlySpan<char> line, out bool hasUrlParts)
    {
        int schemeLength = line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8
            : line.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7 : 0;
        ReadOnlySpan<char> authority = line[schemeLength..];
        int delimiter = authority.IndexOfAny(UrlDelimiters);
        if (schemeLength == 0 && delimiter >= 0 && authority[delimiter] == '/'
            && LooksLikeIp(authority[..delimiter]))
        {
            hasUrlParts = false;
            return line;
        }

        hasUrlParts = schemeLength > 0 || delimiter >= 0;
        ReadOnlySpan<char> host = delimiter >= 0 ? authority[..delimiter] : authority;
        if (schemeLength > 0 && host.Length > 2 && host[0] == '[' && host[^1] == ']')
            return host[1..^1];

        return host;
    }

    private static string? GetError(ReadOnlySpan<char> entry)
    {
        if (ContainsCyrillic(entry))
            return "Используйте punycode для кириллического домена.";

        int slash = entry.IndexOf('/');
        ReadOnlySpan<char> address = slash >= 0 ? entry[..slash] : entry;
        if (HasPort(address))
            return PortMessage;

        if (LooksLikeIp(address))
        {
            if (!TryParseIp(address, out int prefixLimit))
                return IpMessage;

            if (slash >= 0)
            {
                ReadOnlySpan<char> prefix = entry[(slash + 1)..];
                if (prefix.ContainsAnyExcept(Digits)
                    || !int.TryParse(prefix, NumberStyles.None, CultureInfo.InvariantCulture, out int length)
                    || length > prefixLimit)
                    return MaskMessage;
            }

            return null;
        }

        if (entry.StartsWith("*.", StringComparison.Ordinal))
        {
            ReadOnlySpan<char> domain = entry[2..];
            return IsDomain(domain) && !LooksLikeIp(domain)
                ? null : "Укажите корректную маску вида *.example.com.";
        }

        return IsDomain(entry) ? null : "Укажите корректный домен.";
    }

    private static bool LooksLikeIp(ReadOnlySpan<char> value) =>
        value.Contains(':') || (!value.IsEmpty && !value.ContainsAnyExcept(Ipv4Characters));

    private static bool HasPort(ReadOnlySpan<char> address)
    {
        int colon = address.IndexOf(':');
        return (address.StartsWith("[", StringComparison.Ordinal)
                && address.Contains("]:", StringComparison.Ordinal))
            || (colon > 0 && !address[(colon + 1)..].Contains(':') && IsDomain(address[..colon]));
    }

    private static bool TryParseIp(ReadOnlySpan<char> text, out int prefixLimit)
    {
        prefixLimit = 0;
        if (text.IndexOfAny('%', '[', ']') >= 0)
            return false;

        bool ipv6 = text.Contains(':');
        if ((!ipv6 || text.Contains('.')) && !IsIpv4(text[(text.LastIndexOf(':') + 1)..]))
            return false;

        if (!IPAddress.TryParse(text, out IPAddress? address))
            return false;

        prefixLimit = address.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32;
        return true;
    }

    private static bool IsIpv4(ReadOnlySpan<char> address)
    {
        int octetCount = 0;
        while (true)
        {
            int dot = address.IndexOf('.');
            ReadOnlySpan<char> octet = dot >= 0 ? address[..dot] : address;
            if (octet.Length is < 1 or > 3 || (octet.Length > 1 && octet[0] == '0')
                || octet.ContainsAnyExcept(Digits)
                || !byte.TryParse(octet, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return false;

            octetCount++;
            if (dot < 0)
                return octetCount == 4;

            address = address[(dot + 1)..];
        }
    }

    private static bool IsDomain(ReadOnlySpan<char> domain)
    {
        if (domain.Length is < 1 or > 253)
            return false;

        while (true)
        {
            int dot = domain.IndexOf('.');
            ReadOnlySpan<char> label = dot >= 0 ? domain[..dot] : domain;
            if (label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-'
                || label.ContainsAnyExcept(DomainCharacters))
                return false;

            if (dot < 0)
                return true;

            domain = domain[(dot + 1)..];
        }
    }

    private static bool ContainsWhitespace(ReadOnlySpan<char> text)
    {
        foreach (char character in text)
            if (char.IsWhiteSpace(character))
                return true;

        return false;
    }

    private static bool ContainsCyrillic(ReadOnlySpan<char> text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value is >= 0x0400 and <= 0x052F or >= 0x1C80 and <= 0x1C8F
                or >= 0x2DE0 and <= 0x2DFF or >= 0xA640 and <= 0xA69F or >= 0x1E030 and <= 0x1E08F)
                return true;

        return false;
    }
}
