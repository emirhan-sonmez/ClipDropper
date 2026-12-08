using System.Text;

namespace ClipDropper.Core.Http;

public sealed class HttpRequestHead
{
    private HttpRequestHead(string method, string path, IReadOnlyDictionary<string, string> query, bool isHttp11, Dictionary<string, string> headers)
    {
        Method = method;
        Path = path;
        Query = query;
        IsHttp11 = isHttp11;
        Headers = headers;
    }

    public string Method { get; }

    public string Path { get; }

    public IReadOnlyDictionary<string, string> Query { get; }

    public bool IsHttp11 { get; }

    public IReadOnlyDictionary<string, string> Headers { get; }

    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

    public bool WantsKeepAlive
    {
        get
        {
            var connection = Header("Connection");
            if (connection is not null && connection.Contains("close", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return IsHttp11 || (connection is not null && connection.Contains("keep-alive", StringComparison.OrdinalIgnoreCase));
        }
    }

    public static HttpRequestHead? Parse(ReadOnlySpan<byte> head)
    {
        var text = Encoding.Latin1.GetString(head);
        var lines = text.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length != 3 || !IsToken(requestLine[0]) || requestLine[1].Length == 0 || requestLine[1][0] != '/')
        {
            return null;
        }
        var isHttp11 = requestLine[2] switch
        {
            "HTTP/1.1" => true,
            "HTTP/1.0" => false,
            _ => (bool?)null,
        };
        if (isHttp11 is null)
        {
            return null;
        }
        var headers = ParseHeaders(lines.AsSpan(1));
        if (headers is null)
        {
            return null;
        }
        var target = requestLine[1];
        var queryStart = target.IndexOf('?');
        var path = queryStart >= 0 ? target[..queryStart] : target;
        var query = queryStart >= 0 ? ParseQuery(target[(queryStart + 1)..]) : new Dictionary<string, string>();
        return new HttpRequestHead(requestLine[0], path, query, isHttp11.Value, headers);
    }

    private static Dictionary<string, string>? ParseHeaders(ReadOnlySpan<string> lines)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !IsToken(line[..colon]))
            {
                return null;
            }
            var name = line[..colon];
            var value = line[(colon + 1)..].Trim(' ', '\t');
            if (headers.TryGetValue(name, out var existing))
            {
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) || name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                value = existing + ", " + value;
            }
            headers[name] = value;
        }
        return headers;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = part.IndexOf('=');
            var key = Uri.UnescapeDataString(equals >= 0 ? part[..equals] : part);
            var value = equals >= 0 ? Uri.UnescapeDataString(part[(equals + 1)..]) : string.Empty;
            result.TryAdd(key, value);
        }
        return result;
    }

    private static bool IsToken(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }
        foreach (var c in value)
        {
            if (c <= 32 || c >= 127 || "()<>@,;:\\\"/[]?={}".Contains(c))
            {
                return false;
            }
        }
        return true;
    }
}
