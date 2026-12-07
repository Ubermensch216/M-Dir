using System.Net;
using System.Text;

namespace MDir.Features.Markdown;

/// <summary>
/// Lightweight, zero-dependency syntax highlighter for fenced code blocks, benchmarked from M-md's
/// Shiki language list (<c>src/render/highlight.ts</c>, 32 core languages + 60+ aliases) and GitHub
/// Light/Dark token colours. Emits semantic CSS classes (<c>hl-kw</c>, <c>hl-str</c>, <c>hl-com</c>,
/// <c>hl-num</c>, <c>hl-type</c>, <c>hl-fn</c>, <c>hl-tag</c>, <c>hl-attr</c>, <c>hl-add</c>,
/// <c>hl-del</c>, <c>hl-hdr</c>) styled by <see cref="MarkdownHtml"/>.
/// </summary>
internal static class MarkdownHighlighter
{
    private enum LangFamily
    {
        None,
        CLike,
        Python,
        Ruby,
        Shell,
        PowerShell,
        Batch,
        Sql,
        Json,
        Yaml,
        IniToml,
        Markup,
        Css,
        Diff,
        Dockerfile,
        Makefile,
        Markdown,
    }

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["js"] = "javascript", ["mjs"] = "javascript", ["cjs"] = "javascript",
        ["ts"] = "typescript", ["mts"] = "typescript", ["cts"] = "typescript",
        ["jsx"] = "tsx", ["json5"] = "jsonc",
        ["less"] = "scss", ["sass"] = "scss",
        ["c++"] = "cpp", ["cc"] = "cpp", ["cxx"] = "cpp", ["hpp"] = "cpp", ["h"] = "c",
        ["c#"] = "csharp", ["cs"] = "csharp",
        ["sh"] = "bash", ["shell"] = "bash", ["zsh"] = "bash", ["console"] = "bash", ["shellsession"] = "bash",
        ["ps"] = "powershell", ["ps1"] = "powershell", ["pwsh"] = "powershell",
        ["cmd"] = "bat", ["batch"] = "bat",
        ["py"] = "python", ["py3"] = "python",
        ["yml"] = "yaml", ["md"] = "markdown", ["rs"] = "rust", ["rb"] = "ruby", ["kt"] = "kotlin",
        ["golang"] = "go", ["htm"] = "html", ["xhtml"] = "html", ["svg"] = "xml", ["xaml"] = "xml",
        ["dockerfile"] = "docker", ["make"] = "makefile",
        ["properties"] = "ini", ["conf"] = "ini", ["cfg"] = "ini",
        ["text"] = "", ["txt"] = "", ["plain"] = "", ["plaintext"] = "",
    };

    private static readonly Dictionary<string, LangFamily> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["javascript"] = LangFamily.CLike, ["typescript"] = LangFamily.CLike, ["tsx"] = LangFamily.CLike,
        ["c"] = LangFamily.CLike, ["cpp"] = LangFamily.CLike, ["csharp"] = LangFamily.CLike,
        ["java"] = LangFamily.CLike, ["kotlin"] = LangFamily.CLike, ["go"] = LangFamily.CLike,
        ["rust"] = LangFamily.CLike, ["swift"] = LangFamily.CLike, ["php"] = LangFamily.CLike,
        ["python"] = LangFamily.Python,
        ["ruby"] = LangFamily.Ruby,
        ["bash"] = LangFamily.Shell,
        ["powershell"] = LangFamily.PowerShell,
        ["bat"] = LangFamily.Batch,
        ["sql"] = LangFamily.Sql,
        ["json"] = LangFamily.Json, ["jsonc"] = LangFamily.Json,
        ["yaml"] = LangFamily.Yaml,
        ["toml"] = LangFamily.IniToml, ["ini"] = LangFamily.IniToml,
        ["html"] = LangFamily.Markup, ["xml"] = LangFamily.Markup, ["vue"] = LangFamily.Markup,
        ["css"] = LangFamily.Css, ["scss"] = LangFamily.Css,
        ["diff"] = LangFamily.Diff,
        ["docker"] = LangFamily.Dockerfile,
        ["makefile"] = LangFamily.Makefile,
        ["markdown"] = LangFamily.Markdown,
    };

    private static readonly HashSet<string> CLikeKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "async", "await", "base", "break", "case", "catch", "checked", "class", "const",
        "continue", "crate", "debugger", "default", "defer", "delegate", "delete", "do", "dyn", "else",
        "enum", "event", "explicit", "export", "extends", "extern", "fallthrough", "false", "file", "final",
        "finally", "fixed", "fn", "for", "foreach", "from", "func", "function", "get", "go", "goto", "guard",
        "if", "impl", "implements", "import", "in", "init", "inline", "instanceof", "interface", "internal",
        "is", "let", "lock", "loop", "map", "match", "mod", "move", "mut", "namespace", "new", "nil", "null",
        "object", "of", "operator", "out", "override", "package", "params", "private", "protected", "pub",
        "public", "range", "readonly", "record", "ref", "required", "return", "sealed", "select", "self",
        "Self", "set", "sizeof", "stackalloc", "static", "struct", "super", "switch", "template", "this",
        "throw", "throws", "trait", "true", "try", "type", "typedef", "typeof", "unchecked", "undefined",
        "unsafe", "use", "using", "val", "var", "virtual", "void", "volatile", "where", "while", "with", "yield",
    };

    private static readonly HashSet<string> CLikeTypes = new(StringComparer.Ordinal)
    {
        "any", "bool", "boolean", "byte", "char", "decimal", "double", "dynamic", "f32", "f64", "float",
        "i8", "i16", "i32", "i64", "i128", "int", "int8", "int16", "int32", "int64", "isize", "long",
        "never", "nint", "nuint", "number", "Option", "Promise", "Record", "Result", "rune", "sbyte",
        "short", "size_t", "str", "string", "String", "symbol", "u8", "u16", "u32", "u64", "u128",
        "uint", "uint8", "uint16", "uint32", "uint64", "ulong", "unknown", "ushort", "usize", "Vec", "Void",
    };

    private static readonly HashSet<string> PythonKeywords = new(StringComparer.Ordinal)
    {
        "and", "as", "assert", "async", "await", "break", "case", "class", "continue", "def", "del", "elif",
        "else", "except", "False", "finally", "for", "from", "global", "if", "import", "in", "is", "lambda",
        "match", "None", "nonlocal", "not", "or", "pass", "raise", "return", "True", "try", "while", "with", "yield",
    };

    private static readonly HashSet<string> PythonBuiltins = new(StringComparer.Ordinal)
    {
        "bool", "bytes", "dict", "enumerate", "float", "frozenset", "int", "isinstance", "len", "list",
        "map", "object", "open", "print", "range", "self", "set", "str", "super", "tuple", "type", "zip",
    };

    private static readonly HashSet<string> RubyKeywords = new(StringComparer.Ordinal)
    {
        "alias", "and", "begin", "break", "case", "class", "def", "defined?", "do", "else", "elsif", "end",
        "ensure", "false", "for", "if", "in", "module", "next", "nil", "not", "or", "redo", "rescue",
        "retry", "return", "self", "super", "then", "true", "undef", "unless", "until", "when", "while", "yield",
    };

    private static readonly HashSet<string> ShellKeywords = new(StringComparer.Ordinal)
    {
        "case", "do", "done", "elif", "else", "esac", "export", "fi", "for", "function", "if", "in",
        "local", "readonly", "return", "select", "set", "shift", "source", "then", "until", "unset", "while",
    };

    private static readonly HashSet<string> PowerShellKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "begin", "break", "catch", "class", "continue", "data", "do", "dynamicparam", "else", "elseif",
        "end", "enum", "exit", "filter", "finally", "for", "foreach", "from", "function", "if", "in",
        "param", "process", "return", "switch", "throw", "trap", "try", "until", "using", "where", "while",
    };

    private static readonly HashSet<string> SqlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADD", "ALL", "ALTER", "AND", "AS", "ASC", "BETWEEN", "BY", "CASE", "CHECK", "COLUMN", "COMMIT",
        "CONSTRAINT", "CREATE", "CROSS", "DATABASE", "DEFAULT", "DELETE", "DESC", "DISTINCT", "DROP",
        "ELSE", "END", "EXISTS", "EXPLAIN", "FALSE", "FOREIGN", "FROM", "FULL", "GROUP", "HAVING", "IF",
        "IN", "INDEX", "INNER", "INSERT", "INTO", "IS", "JOIN", "KEY", "LEFT", "LIKE", "LIMIT", "NOT",
        "NULL", "OFFSET", "ON", "OR", "ORDER", "OUTER", "PRIMARY", "REFERENCES", "RIGHT", "ROLLBACK",
        "SELECT", "SET", "TABLE", "THEN", "TOP", "TRANSACTION", "TRUE", "UNION", "UNIQUE", "UPDATE",
        "USING", "VALUES", "VIEW", "WHEN", "WHERE", "WITH",
    };

    private static readonly HashSet<string> DockerInstructions = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADD", "ARG", "CMD", "COPY", "ENTRYPOINT", "ENV", "EXPOSE", "FROM", "HEALTHCHECK",
        "LABEL", "MAINTAINER", "ONBUILD", "RUN", "SHELL", "STOPSIGNAL", "USER", "VOLUME", "WORKDIR",
    };

    /// <summary>Extracts the raw language token from a Markdown fence info string.</summary>
    public static string ExtractLangTag(string info)
    {
        string trimmed = info.Trim();
        if (trimmed.Length == 0)
            return string.Empty;

        int end = 0;
        while (end < trimmed.Length && !char.IsWhiteSpace(trimmed[end]) && trimmed[end] != '{')
            end++;
        return trimmed[..end];
    }

    /// <summary>Normalises a fence info string into one of M-md's supported language IDs, or null.</summary>
    public static string? NormalizeLang(string info)
    {
        string raw = ExtractLangTag(info).ToLowerInvariant();
        if (raw.Length == 0)
            return null;

        string id = Aliases.TryGetValue(raw, out string? mapped) ? mapped : raw;
        return id.Length > 0 && Families.ContainsKey(id) ? id : null;
    }

    /// <summary>Highlights <paramref name="code"/> for the given fence info string, returning safe HTML inner markup.</summary>
    public static string Highlight(string code, string info)
    {
        string? lang = NormalizeLang(info);
        if (lang is null || !Families.TryGetValue(lang, out LangFamily family) || family == LangFamily.None)
            return WebUtility.HtmlEncode(code);

        return family switch
        {
            LangFamily.CLike => HighlightCLike(code, lang),
            LangFamily.Python => HighlightScript(code, PythonKeywords, PythonBuiltins, hashComment: true, tripleStrings: true),
            LangFamily.Ruby => HighlightScript(code, RubyKeywords, null, hashComment: true, tripleStrings: false),
            LangFamily.Shell => HighlightShell(code, powerShell: false),
            LangFamily.PowerShell => HighlightShell(code, powerShell: true),
            LangFamily.Batch => HighlightBatch(code),
            LangFamily.Sql => HighlightSql(code),
            LangFamily.Json => HighlightJson(code),
            LangFamily.Yaml => HighlightYaml(code),
            LangFamily.IniToml => HighlightIniToml(code),
            LangFamily.Markup => HighlightMarkup(code),
            LangFamily.Css => HighlightCss(code),
            LangFamily.Diff => HighlightDiff(code),
            LangFamily.Dockerfile => HighlightDockerfile(code),
            LangFamily.Makefile => HighlightMakefile(code),
            LangFamily.Markdown => HighlightMarkdownSource(code),
            _ => WebUtility.HtmlEncode(code),
        };
    }

    private static string HighlightCLike(string code, string lang)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;
        bool isCSharp = lang == "csharp";
        bool isRust = lang == "rust";
        bool isPhp = lang == "php";

        while (i < n)
        {
            char c = code[i];

            // Line comment // or PHP #
            if ((c == '/' && i + 1 < n && code[i + 1] == '/') || (isPhp && c == '#'))
            {
                int end = FindLineEnd(code, i);
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            // Block comment /* ... */
            if (c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            // Preprocessor / attribute / decorator (#include, #if, @Decorator, #[attr])
            if ((c == '#' && (i == 0 || code[i - 1] == '\n' || IsLinePrefixWhitespace(code, i)))
                || (c == '@' && i + 1 < n && (char.IsLetter(code[i + 1]) || code[i + 1] == '_')))
            {
                int end = i + 1;
                if (c == '#' && end < n && code[end] == '[')
                {
                    int close = code.IndexOf(']', end);
                    end = close < 0 ? FindLineEnd(code, i) : close + 1;
                }
                else if (c == '#')
                {
                    while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] == '_'))
                        end++;
                }
                else
                {
                    while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] is '_' or '.'))
                        end++;
                }

                AppendSpan(sb, "hl-kw", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            // C# verbatim string @"..." or interpolated $"..."
            if (isCSharp && c == '@' && i + 1 < n && code[i + 1] == '"')
            {
                int end = i + 2;
                while (end < n)
                {
                    if (code[end] == '"')
                    {
                        if (end + 1 < n && code[end + 1] == '"')
                            end += 2;
                        else
                        {
                            end++;
                            break;
                        }
                    }
                    else
                    {
                        end++;
                    }
                }

                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            // Strings ("...", '...', `...`)
            if (c is '"' or '`' || (c == '\'' && !isRust))
            {
                int end = ScanQuoted(code, i, c, multiline: c == '`');
                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            // Rust char literal 'a' vs lifetime 'a
            if (isRust && c == '\'')
            {
                if (i + 2 < n && (code[i + 2] == '\'' || (code[i + 1] == '\\' && i + 3 < n && code[i + 3] == '\'')))
                {
                    int end = ScanQuoted(code, i, '\'', multiline: false);
                    AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                    i = end;
                    continue;
                }
            }

            // Numbers
            if (char.IsAsciiDigit(c))
            {
                int end = ScanNumber(code, i);
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            // Identifiers
            if (char.IsLetter(c) || c is '_' or '$')
            {
                int end = ScanIdent(code, i);
                string word = code[i..end];
                if (CLikeKeywords.Contains(word))
                    AppendSpan(sb, "hl-kw", word);
                else if (CLikeTypes.Contains(word) || (word.Length > 1 && char.IsUpper(word[0]) && word.Any(char.IsLower)))
                    AppendSpan(sb, "hl-type", word);
                else if (PeekNonSpace(code, end) == '(')
                    AppendSpan(sb, "hl-fn", word);
                else
                    AppendEncoded(sb, word);
                i = end;
                continue;
            }

            AppendEncodedChar(sb, c);
            i++;
        }

        return sb.ToString();
    }

    private static string HighlightScript(string code, HashSet<string> keywords, HashSet<string>? builtins, bool hashComment, bool tripleStrings)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;

        while (i < n)
        {
            char c = code[i];
            if (hashComment && c == '#')
            {
                int end = FindLineEnd(code, i);
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '@' && i + 1 < n && (char.IsLetter(code[i + 1]) || code[i + 1] == '_'))
            {
                int end = i + 1;
                while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] is '_' or '.'))
                    end++;
                AppendSpan(sb, "hl-fn", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (tripleStrings && (c is '"' or '\'') && i + 2 < n && code[i + 1] == c && code[i + 2] == c)
            {
                string delim = new(c, 3);
                int end = code.IndexOf(delim, i + 3, StringComparison.Ordinal);
                end = end < 0 ? n : end + 3;
                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c is '"' or '\'')
            {
                int end = ScanQuoted(code, i, c, multiline: false);
                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                int end = ScanNumber(code, i);
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int end = ScanIdent(code, i);
                string word = code[i..end];
                if (keywords.Contains(word))
                    AppendSpan(sb, "hl-kw", word);
                else if (builtins?.Contains(word) == true || (word.Length > 1 && char.IsUpper(word[0]) && word.Any(char.IsLower)))
                    AppendSpan(sb, "hl-type", word);
                else if (PeekNonSpace(code, end) == '(')
                    AppendSpan(sb, "hl-fn", word);
                else
                    AppendEncoded(sb, word);
                i = end;
                continue;
            }

            AppendEncodedChar(sb, c);
            i++;
        }

        return sb.ToString();
    }

    private static string HighlightShell(string code, bool powerShell)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;
        HashSet<string> keywords = powerShell ? PowerShellKeywords : ShellKeywords;

        while (i < n)
        {
            char c = code[i];
            if (powerShell && c == '<' && i + 1 < n && code[i + 1] == '#')
            {
                int end = code.IndexOf("#>", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '#')
            {
                int end = FindLineEnd(code, i);
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c is '"' or '\'')
            {
                int end = ScanQuoted(code, i, c, multiline: false, escapeChar: powerShell ? '`' : '\\');
                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '$')
            {
                int end = i + 1;
                if (end < n && code[end] == '{')
                {
                    int close = code.IndexOf('}', end);
                    end = close < 0 ? n : close + 1;
                }
                else
                {
                    while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] is '_' or ':' or '?'))
                        end++;
                }

                AppendSpan(sb, "hl-type", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c) && (i == 0 || !char.IsLetterOrDigit(code[i - 1])))
            {
                int end = ScanNumber(code, i);
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int end = i + 1;
                while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] is '_' or '-'))
                    end++;
                string word = code[i..end];
                if (keywords.Contains(word))
                    AppendSpan(sb, "hl-kw", word);
                else if (powerShell && word.Contains('-'))
                    AppendSpan(sb, "hl-fn", word);
                else
                    AppendEncoded(sb, word);
                i = end;
                continue;
            }

            AppendEncodedChar(sb, c);
            i++;
        }

        return sb.ToString();
    }

    private static string HighlightBatch(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("REM ", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("REM", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("::", StringComparison.Ordinal))
                AppendSpan(sb, "hl-com", line);
            else if (trimmed.StartsWith(':'))
                AppendSpan(sb, "hl-fn", line);
            else
                AppendEncoded(sb, line);
        }

        return sb.ToString();
    }

    private static string HighlightSql(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;
        while (i < n)
        {
            char c = code[i];
            if (c == '-' && i + 1 < n && code[i + 1] == '-')
            {
                int end = FindLineEnd(code, i);
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '\'')
            {
                int end = i + 1;
                while (end < n)
                {
                    if (code[end] == '\'')
                    {
                        if (end + 1 < n && code[end + 1] == '\'')
                            end += 2;
                        else
                        {
                            end++;
                            break;
                        }
                    }
                    else
                    {
                        end++;
                    }
                }

                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                int end = ScanNumber(code, i);
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int end = ScanIdent(code, i);
                string word = code[i..end];
                if (SqlKeywords.Contains(word))
                    AppendSpan(sb, "hl-kw", word);
                else if (PeekNonSpace(code, end) == '(')
                    AppendSpan(sb, "hl-fn", word);
                else
                    AppendEncoded(sb, word);
                i = end;
                continue;
            }

            AppendEncodedChar(sb, c);
            i++;
        }

        return sb.ToString();
    }

    private static string HighlightJson(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;
        while (i < n)
        {
            char c = code[i];
            if (c == '/' && i + 1 < n && code[i + 1] == '/')
            {
                int end = FindLineEnd(code, i);
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '"')
            {
                int end = ScanQuoted(code, i, '"', multiline: false);
                bool isKey = PeekNonSpace(code, end) == ':';
                AppendSpan(sb, isKey ? "hl-attr" : "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < n && char.IsAsciiDigit(code[i + 1])))
            {
                int end = ScanNumber(code, c == '-' ? i + 1 : i);
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsLetter(c))
            {
                int end = ScanIdent(code, i);
                string word = code[i..end];
                if (word is "true" or "false" or "null")
                    AppendSpan(sb, "hl-kw", word);
                else
                    AppendEncoded(sb, word);
                i = end;
                continue;
            }

            AppendEncodedChar(sb, c);
            i++;
        }

        return sb.ToString();
    }

    private static string HighlightYaml(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                AppendSpan(sb, "hl-com", line);
                continue;
            }

            int colon = FindYamlColon(line);
            if (colon > 0)
            {
                int prefix = 0;
                while (prefix < colon && line[prefix] is ' ' or '\t' or '-')
                    prefix++;
                if (prefix > 0)
                    AppendEncoded(sb, line.AsSpan(0, prefix));
                AppendSpan(sb, "hl-attr", line.AsSpan(prefix, colon - prefix));
                AppendEncodedChar(sb, ':');
                HighlightYamlValue(sb, line.AsSpan(colon + 1));
            }
            else
            {
                HighlightYamlValue(sb, line.AsSpan());
            }
        }

        return sb.ToString();
    }

    private static int FindYamlColon(string line)
    {
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\'' && !inDouble)
                inSingle = !inSingle;
            else if (c == '"' && !inSingle)
                inDouble = !inDouble;
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || line[i - 1] == ' '))
                return -1;
            else if (c == ':' && !inSingle && !inDouble && (i + 1 == line.Length || line[i + 1] is ' ' or '\t' or '\r'))
                return i;
        }

        return -1;
    }

    private static void HighlightYamlValue(StringBuilder sb, ReadOnlySpan<char> span)
    {
        int comment = -1;
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c == '\'' && !inDouble)
                inSingle = !inSingle;
            else if (c == '"' && !inSingle)
                inDouble = !inDouble;
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || span[i - 1] == ' '))
            {
                comment = i;
                break;
            }
        }

        ReadOnlySpan<char> value = comment >= 0 ? span[..comment] : span;
        string trimmed = value.Trim().ToString();
        if (trimmed is "true" or "false" or "null" or "~")
            AppendSpan(sb, "hl-kw", value);
        else if (trimmed.Length > 0 && (trimmed[0] is '"' or '\''))
            AppendSpan(sb, "hl-str", value);
        else if (trimmed.Length > 0 && double.TryParse(trimmed, System.Globalization.CultureInfo.InvariantCulture, out _))
            AppendSpan(sb, "hl-num", value);
        else
            AppendEncoded(sb, value);

        if (comment >= 0)
            AppendSpan(sb, "hl-com", span[comment..]);
    }

    private static string HighlightIniToml(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith('#') || trimmed.StartsWith(';'))
                AppendSpan(sb, "hl-com", line);
            else if (trimmed.StartsWith('['))
                AppendSpan(sb, "hl-tag", line);
            else if (line.IndexOf('=') is > 0 and int eq)
            {
                AppendSpan(sb, "hl-attr", line.AsSpan(0, eq));
                AppendEncodedChar(sb, '=');
                HighlightYamlValue(sb, line.AsSpan(eq + 1));
            }
            else
            {
                AppendEncoded(sb, line);
            }
        }

        return sb.ToString();
    }

    private static string HighlightMarkup(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;
        while (i < n)
        {
            if (code[i] == '<')
            {
                if (i + 3 < n && code.AsSpan(i, 4).SequenceEqual("<!--"))
                {
                    int end = code.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    end = end < 0 ? n : end + 3;
                    AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                    i = end;
                    continue;
                }

                int close = code.IndexOf('>', i + 1);
                if (close < 0)
                {
                    AppendEncoded(sb, code.AsSpan(i));
                    break;
                }

                HighlightMarkupTag(sb, code.AsSpan(i, close - i + 1));
                i = close + 1;
                continue;
            }

            AppendEncodedChar(sb, code[i]);
            i++;
        }

        return sb.ToString();
    }

    private static void HighlightMarkupTag(StringBuilder sb, ReadOnlySpan<char> tag)
    {
        int i = 0;
        AppendEncodedChar(sb, tag[i++]); // '<'
        if (i < tag.Length && tag[i] is '/' or '!' or '?')
            AppendEncodedChar(sb, tag[i++]);

        int nameStart = i;
        while (i < tag.Length && !char.IsWhiteSpace(tag[i]) && tag[i] is not ('>' or '/'))
            i++;
        if (i > nameStart)
            AppendSpan(sb, "hl-tag", tag[nameStart..i]);

        while (i < tag.Length)
        {
            char c = tag[i];
            if (c is '"' or '\'')
            {
                int start = i++;
                while (i < tag.Length && tag[i] != c)
                    i++;
                if (i < tag.Length)
                    i++;
                AppendSpan(sb, "hl-str", tag[start..i]);
            }
            else if (char.IsLetter(c) || c is '_' or ':' or '@' or 'v')
            {
                int start = i;
                while (i < tag.Length && !char.IsWhiteSpace(tag[i]) && tag[i] is not ('=' or '>' or '/'))
                    i++;
                AppendSpan(sb, "hl-attr", tag[start..i]);
            }
            else
            {
                AppendEncodedChar(sb, c);
                i++;
            }
        }
    }

    private static string HighlightCss(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        int i = 0;
        int n = code.Length;
        int braceDepth = 0;
        while (i < n)
        {
            char c = code[i];
            if (c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '/' && i + 1 < n && code[i + 1] == '/')
            {
                int end = FindLineEnd(code, i);
                AppendSpan(sb, "hl-com", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c is '"' or '\'')
            {
                int end = ScanQuoted(code, i, c, multiline: false);
                AppendSpan(sb, "hl-str", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '{')
            {
                braceDepth++;
                sb.Append('{');
                i++;
                continue;
            }

            if (c == '}')
            {
                braceDepth = Math.Max(0, braceDepth - 1);
                sb.Append('}');
                i++;
                continue;
            }

            if (c == '@' && i + 1 < n && char.IsLetter(code[i + 1]))
            {
                int end = i + 1;
                while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] == '-'))
                    end++;
                AppendSpan(sb, "hl-kw", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (c == '#' && i + 1 < n && IsHexDigit(code[i + 1]) && braceDepth > 0)
            {
                int end = i + 1;
                while (end < n && IsHexDigit(code[end]))
                    end++;
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (braceDepth > 0 && (char.IsLetter(c) || c == '-'))
            {
                int end = i + 1;
                while (end < n && (char.IsLetterOrDigit(code[end]) || code[end] is '-' or '_'))
                    end++;
                if (PeekNonSpace(code, end) == ':')
                    AppendSpan(sb, "hl-attr", code.AsSpan(i, end - i));
                else
                    AppendEncoded(sb, code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            if (char.IsAsciiDigit(c) && braceDepth > 0)
            {
                int end = ScanNumber(code, i);
                while (end < n && (char.IsLetter(code[end]) || code[end] == '%'))
                    end++;
                AppendSpan(sb, "hl-num", code.AsSpan(i, end - i));
                i = end;
                continue;
            }

            AppendEncodedChar(sb, c);
            i++;
        }

        return sb.ToString();
    }

    private static string HighlightDiff(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            if (line.StartsWith("@@", StringComparison.Ordinal))
                AppendSpan(sb, "hl-hdr", line);
            else if (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal))
                AppendSpan(sb, "hl-kw", line);
            else if (line.StartsWith('+'))
                AppendSpan(sb, "hl-add", line);
            else if (line.StartsWith('-'))
                AppendSpan(sb, "hl-del", line);
            else
                AppendEncoded(sb, line);
        }

        return sb.ToString();
    }

    private static string HighlightDockerfile(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                AppendSpan(sb, "hl-com", line);
                continue;
            }

            int lead = line.Length - trimmed.Length;
            int sp = 0;
            while (sp < trimmed.Length && char.IsLetter(trimmed[sp]))
                sp++;
            string word = trimmed[..sp];
            if (sp > 0 && DockerInstructions.Contains(word))
            {
                if (lead > 0)
                    AppendEncoded(sb, line.AsSpan(0, lead));
                AppendSpan(sb, "hl-kw", word);
                AppendEncoded(sb, trimmed.AsSpan(sp));
            }
            else
            {
                AppendEncoded(sb, line);
            }
        }

        return sb.ToString();
    }

    private static string HighlightMakefile(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            if (line.TrimStart().StartsWith('#'))
                AppendSpan(sb, "hl-com", line);
            else if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && line.IndexOf(':') is > 0 and int col && (col + 1 == line.Length || line[col + 1] != '='))
            {
                AppendSpan(sb, "hl-fn", line.AsSpan(0, col));
                AppendEncoded(sb, line.AsSpan(col));
            }
            else
            {
                AppendEncoded(sb, line);
            }
        }

        return sb.ToString();
    }

    private static string HighlightMarkdownSource(string code)
    {
        var sb = new StringBuilder(code.Length + 64);
        string[] lines = code.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
                sb.Append('\n');
            string line = lines[li];
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
                AppendSpan(sb, "hl-hdr", line);
            else if (trimmed.StartsWith('>'))
                AppendSpan(sb, "hl-com", line);
            else if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
                AppendSpan(sb, "hl-kw", line);
            else
                AppendEncoded(sb, line);
        }

        return sb.ToString();
    }

    private static int FindLineEnd(string s, int start)
    {
        int nl = s.IndexOf('\n', start);
        return nl < 0 ? s.Length : nl;
    }

    private static bool IsLinePrefixWhitespace(string s, int index)
    {
        for (int j = index - 1; j >= 0 && s[j] != '\n'; j--)
        {
            if (s[j] is not (' ' or '\t'))
                return false;
        }

        return true;
    }

    private static int ScanQuoted(string s, int start, char quote, bool multiline, char escapeChar = '\\')
    {
        int i = start + 1;
        while (i < s.Length)
        {
            if (s[i] == escapeChar && i + 1 < s.Length)
            {
                i += 2;
                continue;
            }

            if (s[i] == quote)
                return i + 1;
            if (!multiline && s[i] == '\n')
                return i;
            i++;
        }

        return s.Length;
    }

    private static int ScanNumber(string s, int start)
    {
        int i = start;
        if (s[i] == '0' && i + 1 < s.Length && s[i + 1] is 'x' or 'X' or 'b' or 'B')
        {
            i += 2;
            while (i < s.Length && (IsHexDigit(s[i]) || s[i] == '_'))
                i++;
            return i;
        }

        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] is '.' or '_'))
            i++;
        if (i < s.Length && s[i] is 'e' or 'E')
        {
            i++;
            if (i < s.Length && s[i] is '+' or '-')
                i++;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
                i++;
        }

        while (i < s.Length && char.IsAsciiLetter(s[i]))
            i++;
        return i;
    }

    private static int ScanIdent(string s, int start)
    {
        int i = start + 1;
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '$'))
            i++;
        return i;
    }

    private static char PeekNonSpace(string s, int index)
    {
        while (index < s.Length && s[index] is ' ' or '\t')
            index++;
        return index < s.Length ? s[index] : '\0';
    }

    private static bool IsHexDigit(char c) =>
        c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static void AppendSpan(StringBuilder sb, string cssClass, ReadOnlySpan<char> text)
    {
        sb.Append("<span class=\"").Append(cssClass).Append("\">");
        AppendEncoded(sb, text);
        sb.Append("</span>");
    }

    private static void AppendEncoded(StringBuilder sb, ReadOnlySpan<char> text)
    {
        foreach (char c in text)
            AppendEncodedChar(sb, c);
    }

    private static void AppendEncodedChar(StringBuilder sb, char c)
    {
        switch (c)
        {
            case '&': sb.Append("&amp;"); break;
            case '<': sb.Append("&lt;"); break;
            case '>': sb.Append("&gt;"); break;
            case '"': sb.Append("&quot;"); break;
            default: sb.Append(c); break;
        }
    }
}
