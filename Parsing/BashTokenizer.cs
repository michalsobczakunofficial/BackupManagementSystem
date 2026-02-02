using System.Text;

namespace BackupTool.Parsing;

public static class BashTokenizer
{
    private enum Mode { Normal, SingleQuotes, DoubleQuotes }

    public static bool TryTokenize(string line, out List<string> tokens, out string? error)
    {
        error = null;

        var result = new List<string>();
        var sb = new StringBuilder();
        int i = 0;
        var mode = Mode.Normal;
        bool inToken = false;

        void FlushTokenIfAny()
        {
            if (inToken)
            {
                result.Add(sb.ToString());
                sb.Clear();
                inToken = false;
            }
        }

        while (i < line.Length)
        {
            char c = line[i];

            if (mode == Mode.Normal)
            {
                if (char.IsWhiteSpace(c))
                {
                    FlushTokenIfAny();
                    i++;
                    continue;
                }

                if (c == '\'')
                {
                    inToken = true;
                    mode = Mode.SingleQuotes;
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inToken = true;
                    mode = Mode.DoubleQuotes;
                    i++;
                    continue;
                }

                if (c == '\\')
                {
                    inToken = true;
                    i++;
                    if (i >= line.Length)
                    {
                        tokens = result;
                        error = "Trailing backslash.";
                        return false;
                    }
                    sb.Append(line[i]);
                    i++;
                    continue;
                }

                inToken = true;
                sb.Append(c);
                i++;
                continue;
            }

            if (mode == Mode.SingleQuotes)
            {
                inToken = true;

                if (c == '\'')
                {
                    mode = Mode.Normal;
                    i++;
                    continue;
                }

                sb.Append(c);
                i++;
                continue;
            }

            inToken = true;

            if (c == '"')
            {
                mode = Mode.Normal;
                i++;
                continue;
            }

            if (c == '\\')
            {
                i++;
                if (i >= line.Length)
                {
                    tokens = result;
                    error = "Trailing backslash in double quotes.";
                    return false;
                }

                char n = line[i];

                if (n == '\\' || n == '"' || n == '$')
                {
                    sb.Append(n);
                }
                else if (n == '\n')
                {
                    // line continuation
                }
                else
                {
                    sb.Append('\\');
                    sb.Append(n);
                }

                i++;
                continue;
            }

            sb.Append(c);
            i++;
        }

        if (mode != Mode.Normal)
        {
            tokens = result;
            error = mode == Mode.SingleQuotes ? "Unterminated single quotes." : "Unterminated double quotes.";
            return false;
        }

        FlushTokenIfAny();

        tokens = result;
        return true;
    }
}