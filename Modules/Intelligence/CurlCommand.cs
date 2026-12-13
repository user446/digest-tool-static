namespace DigestTool.Intelligence;

internal sealed class CurlCommand(string endpoint)
{
    private bool _post;
    private bool _url;
    private bool _authorization;
    private bool _contentType;
    private bool _json;
    private string? _body;

    public string ReadBody(string command)
    {
        using var words = Words(command).GetEnumerator();
        if (Next(words) != "curl")
        {
            throw new InvalidDataException("Start the request with curl.");
        }

        while (words.MoveNext())
        {
            ReadArgument(words.Current, words);
        }

        if (!_url || !_authorization || !(_contentType || _json) || _body == null)
        {
            throw new InvalidDataException("Supply the OpenRouter URL, authorization placeholder and one JSON body with its content type.");
        }

        return _body;
    }

    private void ReadArgument(string option, IEnumerator<string> words)
    {
        switch (option)
        {
            case "-X" or "--request":
                if (_post || Next(words) != "POST")
                {
                    throw new InvalidDataException("Use a single POST request.");
                }

                _post = true;
                break;
            case "-H" or "--header":
                ReadHeader(Next(words));
                break;
            case "-d" or "--data" or "--data-raw" or "--json" when _body == null:
                _body = Next(words);
                _json = option == "--json";
                break;
            default:
                var url = option == "--url" ? Next(words) : option;
                if (_url || url != endpoint)
                {
                    throw new InvalidDataException("Unsupported curl argument or endpoint. Use one POST to OpenRouter chat completions.");
                }

                _url = true;
                break;
        }
    }

    private void ReadHeader(string header)
    {
        var parts = header.Split(':', 2, StringSplitOptions.TrimEntries);
        if (parts.Length == 2 && parts[0].Equals("Content-Type", StringComparison.OrdinalIgnoreCase) &&
            parts[1].Equals("application/json", StringComparison.OrdinalIgnoreCase) && !_contentType)
        {
            _contentType = true;
            return;
        }

        if (parts.Length == 2 && parts[0].Equals("Authorization", StringComparison.OrdinalIgnoreCase) &&
            parts[1] is "Bearer $OPENROUTER_API_KEY" or "Bearer ${OPENROUTER_API_KEY}" && !_authorization)
        {
            _authorization = true;
            return;
        }

        throw new InvalidDataException("Use only application/json and Authorization with Bearer $OPENROUTER_API_KEY. Never paste a key.");
    }

    private static string Next(IEnumerator<string> words)
    {
        return words.MoveNext() ? words.Current : throw new InvalidDataException("Incomplete curl command.");
    }

    private static IEnumerable<string> Words(string command)
    {
        var text = command.Replace("\\\r\n", " ").Replace("\\\n", " ");
        for (var index = 0; index < text.Length;)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            if (text[index] is '\'' or '"')
            {
                var end = text.IndexOf(text[index], index + 1);
                if (end < 0 || end + 1 < text.Length && !char.IsWhiteSpace(text[end + 1]))
                {
                    throw new InvalidDataException("Check curl quotes. Use single quotes around the JSON body.");
                }

                yield return text[(index + 1)..end];
                index = end + 1;
                continue;
            }

            var start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            yield return text[start..index];
        }
    }
}
