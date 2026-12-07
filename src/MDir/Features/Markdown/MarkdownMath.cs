using System.Net;
using System.Text;

namespace MDir.Features.Markdown;

/// <summary>
/// Converts LaTeX math expressions (<c>$...$</c>, <c>$$...$$</c>, <c>```math</c>) into script-free,
/// IE11-compatible HTML math (stacked fractions, roots, big operators with limits, superscripts/subscripts,
/// Greek letters, arrows, matrices/cases). Benchmarked from M-md's KaTeX preview support.
/// </summary>
internal static class MarkdownMath
{
    private static readonly Dictionary<string, string> Symbols = new(StringComparer.Ordinal)
    {
        // Greek lowercase
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ϵ", ["varepsilon"] = "ε",
        ["zeta"] = "ζ", ["eta"] = "η", ["theta"] = "θ", ["vartheta"] = "ϑ", ["iota"] = "ι", ["kappa"] = "κ",
        ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["xi"] = "ξ", ["omicron"] = "ο", ["pi"] = "π", ["varpi"] = "ϖ",
        ["rho"] = "ρ", ["varrho"] = "ϱ", ["sigma"] = "σ", ["varsigma"] = "ς", ["tau"] = "τ", ["upsilon"] = "υ",
        ["phi"] = "ϕ", ["varphi"] = "φ", ["chi"] = "χ", ["psi"] = "ψ", ["omega"] = "ω",
        // Greek uppercase
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ", ["Xi"] = "Ξ",
        ["Pi"] = "Π", ["Sigma"] = "Σ", ["Upsilon"] = "Υ", ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",
        // Big operators
        ["sum"] = "∑", ["prod"] = "∏", ["coprod"] = "∐", ["int"] = "∫", ["iint"] = "∬", ["iiint"] = "∭", ["oint"] = "∮",
        ["bigcup"] = "⋃", ["bigcap"] = "⋂", ["bigoplus"] = "⨁", ["bigotimes"] = "⨂", ["bigvee"] = "⋁", ["bigwedge"] = "⋀",
        // Binary operators & relations
        ["pm"] = "±", ["mp"] = "∓", ["times"] = "×", ["div"] = "÷", ["cdot"] = "·", ["ast"] = "∗", ["star"] = "⋆",
        ["circ"] = "∘", ["bullet"] = "•", ["oplus"] = "⊕", ["ominus"] = "⊖", ["otimes"] = "⊗", ["odot"] = "⊙",
        ["leq"] = "≤", ["le"] = "≤", ["geq"] = "≥", ["ge"] = "≥", ["neq"] = "≠", ["ne"] = "≠",
        ["approx"] = "≈", ["equiv"] = "≡", ["sim"] = "∼", ["simeq"] = "≃", ["cong"] = "≅", ["propto"] = "∝",
        ["ll"] = "≪", ["gg"] = "≫", ["prec"] = "≺", ["succ"] = "≻", ["perp"] = "⊥", ["parallel"] = "∥", ["mid"] = "∣",
        // Set & logic
        ["in"] = "∈", ["notin"] = "∉", ["ni"] = "∋", ["subset"] = "⊂", ["supset"] = "⊃", ["subseteq"] = "⊆", ["supseteq"] = "⊇",
        ["cup"] = "∪", ["cap"] = "∩", ["setminus"] = "∖", ["emptyset"] = "∅", ["varnothing"] = "∅",
        ["forall"] = "∀", ["exists"] = "∃", ["nexists"] = "∄", ["neg"] = "¬", ["lnot"] = "¬",
        ["land"] = "∧", ["wedge"] = "∧", ["lor"] = "∨", ["vee"] = "∨", ["therefore"] = "∴", ["because"] = "∵",
        ["top"] = "⊤", ["bot"] = "⊥", ["vdash"] = "⊢", ["models"] = "⊨",
        // Arrows
        ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←", ["gets"] = "←", ["leftrightarrow"] = "↔",
        ["Rightarrow"] = "⇒", ["Leftarrow"] = "⇐", ["Leftrightarrow"] = "⇔", ["iff"] = "⇔", ["implies"] = "⇒",
        ["uparrow"] = "↑", ["downarrow"] = "↓", ["Uparrow"] = "⇑", ["Downarrow"] = "⇓", ["mapsto"] = "↦",
        ["longrightarrow"] = "⟶", ["longleftarrow"] = "⟵", ["Longrightarrow"] = "⟹", ["Longleftrightarrow"] = "⟺",
        // Misc symbols
        ["infty"] = "∞", ["partial"] = "∂", ["nabla"] = "∇", ["hbar"] = "ℏ", ["ell"] = "ℓ", ["wp"] = "℘",
        ["Re"] = "ℜ", ["Im"] = "ℑ", ["aleph"] = "ℵ", ["angle"] = "∠", ["triangle"] = "△", ["square"] = "□",
        ["cdots"] = "⋯", ["ldots"] = "…", ["dots"] = "…", ["vdots"] = "⋮", ["ddots"] = "⋱",
        ["prime"] = "′", ["degree"] = "°", ["deg"] = "°", ["dagger"] = "†", ["ddagger"] = "‡",
        ["lfloor"] = "⌊", ["rfloor"] = "⌋", ["lceil"] = "⌈", ["rceil"] = "⌉", ["langle"] = "⟨", ["rangle"] = "⟩",
        ["{"] = "{", ["}"] = "}", ["|"] = "‖", ["%"] = "%", ["&"] = "&", ["#"] = "#", ["_"] = "_", ["$"] = "$",
        // Spaces
        [","] = "\u2009", [";"] = "\u2005", [":"] = "\u2005", ["!"] = "", [" "] = " ", ["quad"] = "\u2003", ["qquad"] = "\u2003\u2003",
        // Standard functions (upright)
        ["sin"] = "sin", ["cos"] = "cos", ["tan"] = "tan", ["cot"] = "cot", ["sec"] = "sec", ["csc"] = "csc",
        ["arcsin"] = "arcsin", ["arccos"] = "arccos", ["arctan"] = "arctan", ["sinh"] = "sinh", ["cosh"] = "cosh", ["tanh"] = "tanh",
        ["log"] = "log", ["ln"] = "ln", ["exp"] = "exp", ["lim"] = "lim", ["limsup"] = "lim sup", ["liminf"] = "lim inf",
        ["max"] = "max", ["min"] = "min", ["sup"] = "sup", ["inf"] = "inf", ["det"] = "det", ["dim"] = "dim",
        ["ker"] = "ker", ["deg"] = "deg", ["gcd"] = "gcd", ["arg"] = "arg", ["mod"] = "mod", ["bmod"] = "mod", ["pmod"] = "mod",
    };

    private static readonly HashSet<string> BigOps = new(StringComparer.Ordinal)
    {
        "sum", "prod", "coprod", "int", "iint", "iiint", "oint", "lim", "limsup", "liminf", "max", "min", "sup", "inf",
        "bigcup", "bigcap", "bigoplus", "bigotimes",
    };

    private static readonly Dictionary<char, string> BlackboardBold = new()
    {
        ['C'] = "ℂ", ['H'] = "ℍ", ['N'] = "ℕ", ['P'] = "ℙ", ['Q'] = "ℚ", ['R'] = "ℝ", ['Z'] = "ℤ",
    };

    public static string RenderInline(string tex)
    {
        string body = RenderCore(tex, display: false);
        return $"<span class=\"math-inline\">{body}</span>";
    }

    public static string RenderDisplay(string tex)
    {
        string body = RenderCore(tex, display: true);
        return $"<div class=\"math-display\">{body}</div>\n";
    }

    private static string RenderCore(string tex, bool display)
    {
        if (string.IsNullOrWhiteSpace(tex))
            return string.Empty;

        var parser = new Parser(tex.Trim(), display);
        return parser.ParseUntil(endChar: '\0');
    }

    private sealed class Parser(string src, bool display)
    {
        private int _pos;

        public string ParseUntil(char endChar, string? endEnv = null)
        {
            var sb = new StringBuilder();
            while (_pos < src.Length)
            {
                char c = src[_pos];
                if (endChar != '\0' && c == endChar)
                {
                    _pos++;
                    break;
                }

                if (endEnv is not null && c == '\\' && src.AsSpan(_pos).StartsWith("\\end{", StringComparison.Ordinal))
                {
                    int close = src.IndexOf('}', _pos + 5);
                    if (close > _pos + 5 && src[(_pos + 5)..close] == endEnv)
                    {
                        _pos = close + 1;
                        break;
                    }
                }

                if (char.IsWhiteSpace(c))
                {
                    _pos++;
                    if (sb.Length > 0 && sb[^1] != ' ')
                        sb.Append(' ');
                    continue;
                }

                string atom = ParseAtom();
                if (atom.Length == 0)
                    continue;

                // Attach following ^ and _ scripts to the atom.
                string? sub = null;
                string? sup = null;
                while (true)
                {
                    SkipSpaces();
                    if (_pos < src.Length && src[_pos] == '_' && sub is null)
                    {
                        _pos++;
                        sub = ParseScriptArg();
                    }
                    else if (_pos < src.Length && src[_pos] == '^' && sup is null)
                    {
                        _pos++;
                        sup = ParseScriptArg();
                    }
                    else
                    {
                        break;
                    }
                }

                if (sub is not null && sup is not null)
                    sb.Append(atom).Append("<span class=\"m-scripts\"><span class=\"m-sup\">").Append(sup).Append("</span><span class=\"m-sub\">").Append(sub).Append("</span></span>");
                else if (sup is not null)
                    sb.Append(atom).Append("<sup>").Append(sup).Append("</sup>");
                else if (sub is not null)
                    sb.Append(atom).Append("<sub>").Append(sub).Append("</sub>");
                else
                    sb.Append(atom);
            }

            return sb.ToString().Trim();
        }

        private string ParseScriptArg()
        {
            SkipSpaces();
            if (_pos >= src.Length)
                return string.Empty;
            if (src[_pos] == '{')
            {
                _pos++;
                return ParseUntil('}');
            }

            return ParseAtom();
        }

        private string ParseGroupOrAtom()
        {
            SkipSpaces();
            if (_pos >= src.Length)
                return string.Empty;
            if (src[_pos] == '{')
            {
                _pos++;
                return ParseUntil('}');
            }

            return ParseAtom();
        }

        private string ParseAtom()
        {
            SkipSpaces();
            if (_pos >= src.Length)
                return string.Empty;

            char c = src[_pos];
            if (c == '{')
            {
                _pos++;
                return ParseUntil('}');
            }

            if (c == '\\')
                return ParseCommand();

            if (c == '~')
            {
                _pos++;
                return "&nbsp;";
            }

            if (c is '+' or '-' or '=' or '<' or '>')
            {
                _pos++;
                string op = c == '-' ? "−" : WebUtility.HtmlEncode(c.ToString());
                return $"<span class=\"m-op-bin\">{op}</span>";
            }

            _pos++;
            if (char.IsAsciiLetter(c))
                return $"<var>{c}</var>";

            return WebUtility.HtmlEncode(c.ToString());
        }

        private string ParseCommand()
        {
            _pos++; // skip '\'
            if (_pos >= src.Length)
                return string.Empty;

            // Escaped line break "\\"
            if (src[_pos] == '\\')
            {
                _pos++;
                return "<br>";
            }

            // Single non-letter symbol command (\,, \;, \{, \}, etc.)
            if (!char.IsAsciiLetter(src[_pos]))
            {
                string sym = src[_pos++].ToString();
                return Symbols.TryGetValue(sym, out string? mapped) ? mapped : WebUtility.HtmlEncode(sym);
            }

            int start = _pos;
            while (_pos < src.Length && char.IsAsciiLetter(src[_pos]))
                _pos++;
            string cmd = src[start.._pos];

            switch (cmd)
            {
                case "frac" or "dfrac" or "tfrac":
                {
                    string num = ParseGroupOrAtom();
                    string den = ParseGroupOrAtom();
                    return $"<span class=\"m-frac\"><span class=\"m-num\">{num}</span><span class=\"m-den\">{den}</span></span>";
                }
                case "binom" or "dbinom" or "tbinom":
                {
                    string top = ParseGroupOrAtom();
                    string bot = ParseGroupOrAtom();
                    return $"(<span class=\"m-binom\"><span class=\"m-binom-top\">{top}</span><span class=\"m-binom-bot\">{bot}</span></span>)";
                }
                case "sqrt":
                {
                    SkipSpaces();
                    string? idx = null;
                    if (_pos < src.Length && src[_pos] == '[')
                    {
                        _pos++;
                        idx = ParseUntil(']');
                    }

                    string rad = ParseGroupOrAtom();
                    string sup = string.IsNullOrEmpty(idx) ? string.Empty : $"<sup class=\"m-root-idx\">{idx}</sup>";
                    return $"{sup}√<span class=\"m-rad\">{rad}</span>";
                }
                case "text" or "textrm" or "mathrm" or "operatorname":
                {
                    string inner = ParseRawGroup();
                    return $"<span class=\"m-rm\">{WebUtility.HtmlEncode(inner)}</span>";
                }
                case "mathbf" or "textbf" or "boldsymbol" or "bm":
                {
                    string inner = ParseGroupOrAtom();
                    return $"<strong>{inner}</strong>";
                }
                case "mathbb":
                {
                    string inner = ParseRawGroup();
                    var bb = new StringBuilder();
                    foreach (char ch in inner)
                        bb.Append(BlackboardBold.TryGetValue(ch, out string? mapped) ? mapped : WebUtility.HtmlEncode(ch.ToString()));
                    return $"<span class=\"m-rm\">{bb}</span>";
                }
                case "bar" or "overline":
                    return $"<span class=\"m-over\">{ParseGroupOrAtom()}</span>";
                case "underline":
                    return $"<span class=\"m-under\">{ParseGroupOrAtom()}</span>";
                case "boxed":
                    return $"<span class=\"m-box\">{ParseGroupOrAtom()}</span>";
                case "hat" or "widehat":
                    return $"{ParseGroupOrAtom()}\u0302";
                case "tilde" or "widetilde":
                    return $"{ParseGroupOrAtom()}\u0303";
                case "vec":
                    return $"{ParseGroupOrAtom()}\u20D7";
                case "dot":
                    return $"{ParseGroupOrAtom()}\u0307";
                case "ddot":
                    return $"{ParseGroupOrAtom()}\u0308";
                case "left" or "right":
                {
                    SkipSpaces();
                    if (_pos >= src.Length)
                        return string.Empty;
                    if (src[_pos] == '.')
                    {
                        _pos++;
                        return string.Empty;
                    }

                    if (src[_pos] == '\\')
                        return ParseCommand();
                    return WebUtility.HtmlEncode(src[_pos++].ToString());
                }
                case "big" or "Big" or "bigg" or "Bigg" or "displaystyle" or "textstyle" or "limits" or "nolimits":
                    return string.Empty;
                case "begin":
                    return ParseEnvironment();
            }

            if (BigOps.Contains(cmd))
            {
                string glyph = Symbols.TryGetValue(cmd, out string? sym) ? sym : cmd;
                string cls = display ? "m-bigop m-bigop-lg" : "m-bigop";
                return $"<span class=\"{cls}\">{WebUtility.HtmlEncode(glyph)}</span>";
            }

            if (Symbols.TryGetValue(cmd, out string? mappedSym))
            {
                bool isFunc = mappedSym.Length > 1 && char.IsAsciiLetter(mappedSym[0]);
                return isFunc ? $"<span class=\"m-rm\">{EscapeText(mappedSym)}</span>" : EscapeText(mappedSym);
            }

            return EscapeText("\\" + cmd);
        }

        private string ParseEnvironment()
        {
            string env = ParseRawGroup().Trim();
            string raw = ReadUntilEndEnvironment(env);
            string[] rows = raw.Split(@"\\", StringSplitOptions.None);
            var sb = new StringBuilder();
            string open = env switch
            {
                "pmatrix" => "(",
                "bmatrix" => "[",
                "Bmatrix" => "{",
                "vmatrix" => "|",
                "Vmatrix" => "‖",
                "cases" => "{",
                _ => string.Empty,
            };
            string close = env switch
            {
                "pmatrix" => ")",
                "bmatrix" => "]",
                "Bmatrix" => "}",
                "vmatrix" => "|",
                "Vmatrix" => "‖",
                _ => string.Empty,
            };

            if (open.Length > 0)
                sb.Append("<span class=\"m-delim\">").Append(open).Append("</span>");
            sb.Append("<span class=\"m-matrix\">");
            foreach (string row in rows)
            {
                if (row.Trim().Length == 0)
                    continue;
                sb.Append("<span class=\"m-mrow\">");
                string[] cells = row.Split('&');
                foreach (string cell in cells)
                {
                    string rendered = new Parser(cell.Trim(), display: false).ParseUntil('\0');
                    sb.Append("<span class=\"m-mcell\">").Append(rendered).Append("</span>");
                }

                sb.Append("</span>");
            }

            sb.Append("</span>");
            if (close.Length > 0)
                sb.Append("<span class=\"m-delim\">").Append(close).Append("</span>");
            return sb.ToString();
        }

        private string ReadUntilEndEnvironment(string env)
        {
            string marker = $@"\end{{{env}}}";
            int idx = src.IndexOf(marker, _pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                string rest = src[_pos..];
                _pos = src.Length;
                return rest;
            }

            string content = src[_pos..idx];
            _pos = idx + marker.Length;
            return content;
        }

        private string ParseRawGroup()
        {
            SkipSpaces();
            if (_pos >= src.Length)
                return string.Empty;
            if (src[_pos] != '{')
                return src[_pos++].ToString();

            _pos++;
            int start = _pos;
            int depth = 1;
            while (_pos < src.Length && depth > 0)
            {
                if (src[_pos] == '{')
                    depth++;
                else if (src[_pos] == '}')
                    depth--;
                _pos++;
            }

            return src[start..(_pos - (depth == 0 ? 1 : 0))];
        }

        private void SkipSpaces()
        {
            while (_pos < src.Length && char.IsWhiteSpace(src[_pos]))
                _pos++;
        }

        private static string EscapeText(string s) => s
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }
}
