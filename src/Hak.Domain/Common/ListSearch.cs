using System.Globalization;
using System.Text.RegularExpressions;

namespace Hak.Domain.Common;

/// <summary>
/// Ô tìm thông minh của các danh sách, chạy ở máy chủ trên toàn bộ dữ liệu (không chỉ trang đã tải). Cùng cách hiểu với `web/src/filter.ts`,
/// hai bên chạy chung bộ ca tests/search-cases.json: nhiều từ (đủ mọi từ mới khớp), không phân biệt hoa thường, dấu và dấu câu, cụm trong ngoặc kép,
/// OR (hoặc |), NOT (hoặc dấu - trước từ, cụm, ngoặc), ngoặc để nhóm, trường kh:, tk:, vt:, so: (danh sách khai trường nào thì nhận trường đó),
/// so sánh số tiền (&gt;500tr, &lt;= 2 tỷ, =100.000, !=0, 10tr..50tr, &lt;-5tr; so theo đúng dấu của số trên danh sách). Từ viết giống số tiền mà không đọc được thì báo lỗi (<see cref="Errors"/>), không coi là từ khóa.
/// Thứ tự ưu tiên: NOT, rồi OR, cuối cùng các điều kiện đứng cạnh nhau là "và". Điều kiện số tiền đứng cạnh nhau phải đúng trên cùng một số;
/// trường kh, tk, vt đứng cạnh nhau phải đúng trên cùng một dòng chứng từ.
/// </summary>
public sealed partial class ListSearch
{
    /// <summary>Số tiền trong điều kiện phải nhỏ hơn mức này (một triệu tỷ).</summary>
    public const decimal Limit = 1_000_000_000_000_000m;

    /// <summary>Số chữ số lẻ tối đa của số tiền trong điều kiện, như chỗ lưu.</summary>
    public const int MaxDecimals = MoneyMath.StorageScale;

    /// <summary>Trường đối tượng (khách hàng, nhà cung cấp, nhân viên): kh:, dt:, ncc:.</summary>
    public const string Partner = "kh";
    /// <summary>Trường tài khoản: tk:131 gồm 1311, 1312; gõ chữ thì tìm trong tên tài khoản.</summary>
    public const string Account = "tk";
    /// <summary>Trường vật tư, hàng hóa: vt:.</summary>
    public const string Item = "vt";
    /// <summary>Trường số chứng từ: so:.</summary>
    public const string Number = "so";

    private static readonly Dictionary<string, string> FieldNames = new() { ["kh"] = Partner, ["dt"] = Partner, ["ncc"] = Partner, ["tk"] = Account, ["vt"] = Item, ["so"] = Number };
    private static readonly Dictionary<string, string> FieldLabels = new() { [Partner] = "đối tượng", [Account] = "tài khoản", [Item] = "vật tư", [Number] = "số chứng từ" };

    private abstract record Node;
    private sealed record WordNode(string Word) : Node;
    private sealed record AmountNode(string Op, decimal Value) : Node;
    private sealed record FieldNode(string Field, string Value) : Node;
    private sealed record NotNode(Node X) : Node;
    private sealed record OrNode(List<Node> Xs) : Node;
    private sealed record AndNode(List<Node> Xs) : Node;

    private readonly List<string> _words = [];
    private readonly List<(string Op, decimal Value)> _amounts = [];
    private readonly List<string> _errors = [];
    private readonly HashSet<string> _fields = [];
    private Node? _root;

    public bool IsEmpty => _root is null;
    public bool HasAmount => _amounts.Count > 0;
    public IReadOnlyList<(string Op, decimal Value)> Amounts => _amounts;
    public IReadOnlyList<string> Words => _words;

    /// <summary>Các trường (kh, tk, vt, so) truy vấn có dùng.</summary>
    public IReadOnlyCollection<string> Fields => _fields;

    /// <summary>
    /// Giá trị của <paramref name="field"/> mà MỌI dòng khớp đều phải có: điều kiện trường đứng ở tầng AND ngoài cùng, không nằm trong OR hay NOT (đợt 7, 28/12/2026).
    /// Dùng để lọc bớt ở CSDL trước khi so đủ ở máy chủ; bỏ qua nó thì kết quả vẫn đúng, chỉ chậm hơn.
    /// </summary>
    public IReadOnlyList<string> Required(string field) => _root is null ? [] : Flat([_root]).OfType<FieldNode>().Where(f => f.Field == field).Select(f => f.Value).ToList();

    /// <summary>
    /// Điều kiện số tiền mà MỌI dòng khớp đều phải thỏa, khi dòng chỉ có MỘT số tiền (như số tiền của chứng từ): điều kiện đứng ở tầng AND ngoài cùng,
    /// không nằm trong OR hay NOT (28/12/2026). Dùng để lọc bớt ở CSDL trước khi so đủ ở máy chủ; bỏ qua thì kết quả vẫn đúng, chỉ chậm hơn.
    /// Dòng có nhiều số tiền thì không dùng được: ở đó mỗi điều kiện chỉ cần một trong các số thỏa.
    /// </summary>
    public IReadOnlyList<(string Op, decimal Value)> RequiredAmounts() => _root is null || _errors.Count > 0 ? [] : Flat([_root]).OfType<AmountNode>().Select(a => (a.Op, a.Value)).ToList();

    /// <summary>Một giá trị trường (đã bỏ dấu, như trong truy vấn) có khớp chữ <paramref name="text"/> không, theo đúng cách so của ô tìm.</summary>
    public static bool FieldMatches(string field, string value, string? text) => FieldHit(field, value, [text]);

    /// <summary>Truy vấn dùng trường của dòng chi tiết (kh, tk, vt): danh sách phải đọc dòng chi tiết để so.</summary>
    public bool UsesLines => _fields.Any(f => f != Number);

    /// <summary>Các điều kiện viết giống số tiền mà không đọc được (sai số, đơn vị lạ, quá lớn, quá 4 chữ số lẻ), ngoặc, OR, NOT thiếu vế, trường danh sách không nhận.</summary>
    public IReadOnlyList<string> Errors => _errors;

    /// <summary><paramref name="fields"/>: các trường danh sách này lọc được (<see cref="Partner"/>, <see cref="Account"/>…); trường khác báo lỗi.</summary>
    public static ListSearch Parse(string? text, params string[] fields)
    {
        var s = new ListSearch();
        var reader = new Reader(s, Items(s, Tokens(text ?? ""), fields));
        s._root = reader.Read();
        return s;
    }

    private enum Kind { Word, Phrase, Open, Close }
    private sealed record Tok(Kind Kind, string Raw, bool Neg = false, string Field = "");

    /// <summary>
    /// Tách truy vấn thành từ và cụm, nối lại điều kiện số viết có khoảng trắng: "&gt; 500 tr" là "&gt;500tr", "&gt; = 5tr" là "&gt;=5tr".
    /// "-từ", "-(…)" và -"cụm" là không khớp; kh:"cụm" là trường với giá trị có khoảng trắng.
    /// </summary>
    private static List<Tok> Tokens(string text)
    {
        var parts = new List<Tok>();
        foreach (Match m in TokenPattern().Matches(text.Normalize(System.Text.NormalizationForm.FormC)))
        {
            if (m.Groups[3].Success) parts.Add(new Tok(Kind.Phrase, m.Groups[3].Value, m.Groups[1].Length > 0, m.Groups[2].Value));
            else if (m.Groups[4].Success) parts.Add(new Tok(Kind.Open, "(", m.Groups[4].Length > 1));
            else if (m.Groups[5].Success) parts.Add(new Tok(Kind.Close, ")"));
            else parts.Add(new Tok(Kind.Word, Symbols(m.Groups[6].Value)));
        }
        var terms = new List<Tok>();
        for (var i = 0; i < parts.Count; i++)
        {
            var tok = parts[i];
            if (tok.Kind == Kind.Word)
            {
                var raw = tok.Raw;
                bool Next(out string next) { next = i + 1 < parts.Count && parts[i + 1].Kind == Kind.Word ? parts[i + 1].Raw : ""; return next.Length > 0; }
                while (OnlyOperator().IsMatch(raw) && Next(out var n) && (StartsNumber().IsMatch(n) || OnlyOperator().IsMatch(n))) raw += parts[++i].Raw;
                if (WithoutUnit().IsMatch(raw) && Next(out var u) && Exponent(u) > 0 && LettersOnly().IsMatch(u)) raw += parts[++i].Raw;
                tok = tok with { Raw = raw };
            }
            terms.Add(tok);
        }
        return terms;
    }

    private static string Symbols(string token) => token.Replace("≥", ">=").Replace("≤", "<=").Replace("≠", "!=").Replace("<>", "!=");

    private enum ItemKind { Open, Close, Or, Not, Leaf }
    private sealed record Piece(ItemKind Kind, Node? Node = null);

    private static readonly string[] Keywords = ["OR", "|", "NOT", "AND"];

    /// <summary>Đổi các từ đã tách thành ngoặc, OR, NOT và điều kiện lá (từ, số tiền, trường).</summary>
    private static List<Piece> Items(ListSearch s, List<Tok> toks, string[] allow)
    {
        var items = new List<Piece>();
        for (var j = 0; j < toks.Count; j++)
        {
            var tok = toks[j];
            if (tok.Kind == Kind.Open) { if (tok.Neg) items.Add(new Piece(ItemKind.Not)); items.Add(new Piece(ItemKind.Open)); continue; }
            if (tok.Kind == Kind.Close) { items.Add(new Piece(ItemKind.Close)); continue; }
            if (tok.Kind == Kind.Word && !tok.Neg)
            {
                if (tok.Raw is "OR" or "|") { items.Add(new Piece(ItemKind.Or)); continue; }
                if (tok.Raw == "NOT") { items.Add(new Piece(ItemKind.Not)); continue; }
                if (tok.Raw == "AND") continue;
            }
            var (raw, neg, field) = (tok.Raw, tok.Neg, tok.Field);
            var phrase = tok.Kind == Kind.Phrase;
            if (!phrase && NegWord().IsMatch(raw)) { neg = true; raw = raw[1..]; }
            if (!phrase && FieldToken().Match(raw) is { Success: true } f && FieldNames.ContainsKey(VnText.Plain(f.Groups[1].Value))) { field = f.Groups[1].Value + ":"; raw = f.Groups[2].Value; }
            Node? node;
            if (field.Length > 0 && FieldNames.ContainsKey(VnText.Plain(field[..^1])))
            {
                var value = raw;
                if (value.Length == 0 && !phrase && j + 1 < toks.Count && toks[j + 1].Kind is Kind.Phrase or Kind.Word && toks[j + 1].Field.Length == 0 && !Keywords.Contains(toks[j + 1].Raw)) value = toks[++j].Raw;
                node = s.FieldLeaf(field[..^1], value, allow);
            }
            else if (phrase)
            {
                var w = VnText.Plain(field + raw);
                node = w.Length > 0 ? s.WordLeaf(w) : null;
            }
            else node = s.PlainLeaf(raw);
            if (node is not null && neg) node = new NotNode(node);
            items.Add(new Piece(ItemKind.Leaf, node));
        }
        return items;
    }

    private WordNode WordLeaf(string w) { _words.Add(w); return new WordNode(w); }

    private Node? PlainLeaf(string raw)
    {
        var amount = Amount(raw, out var error);
        if (error is not null) { _errors.Add(error); return null; }
        if (amount is not null)
        {
            _amounts.AddRange(amount);
            return amount.Count == 1 ? new AmountNode(amount[0].Item1, amount[0].Item2) : new AndNode(amount.Select(a => (Node)new AmountNode(a.Item1, a.Item2)).ToList());
        }
        var word = VnText.Plain(raw);
        return word.Length > 0 ? WordLeaf(word) : null;
    }

    private FieldNode? FieldLeaf(string name, string raw, string[] allow)
    {
        var field = FieldNames[VnText.Plain(name)];
        var value = VnText.Plain(raw);
        if (value.Length == 0) { _errors.Add($"Điều kiện \"{name}:\" chưa có giá trị (ví dụ {name}:\"Đại Hiệp\")."); return null; }
        if (!allow.Contains(field)) { _errors.Add($"Danh sách này không lọc theo {FieldLabels[field]} ({name}:)."); return null; }
        _fields.Add(field);
        return new FieldNode(field, value);
    }

    /// <summary>Đọc ngoặc, OR, NOT theo thứ tự ưu tiên; cùng cách với lớp Reader của filter.ts.</summary>
    private sealed class Reader(ListSearch s, List<Piece> items)
    {
        private int _i;
        private ItemKind? Peek => _i < items.Count ? items[_i].Kind : null;
        private const string OrError = "Từ OR cần điều kiện ở cả hai bên (ví dụ keo OR dăm).";

        public Node? Read()
        {
            var node = And();
            while (_i < items.Count)
            {
                s._errors.Add("Thừa dấu đóng ngoặc \")\".");
                _i++;
                if (And() is not null) return null;
            }
            return node;
        }

        private Node? And()
        {
            var xs = new List<Node>();
            while (_i < items.Count && Peek != ItemKind.Close)
            {
                if (Peek == ItemKind.Or) { s._errors.Add(OrError); _i++; continue; }
                if (Or() is { } x) xs.Add(x);
            }
            return xs.Count switch { 0 => null, 1 => xs[0], _ => new AndNode(xs) };
        }

        private Node? Or()
        {
            var xs = new List<Node>();
            if (Unary() is { } first) xs.Add(first);
            while (Peek == ItemKind.Or)
            {
                _i++;
                if (_i >= items.Count || Peek is ItemKind.Close or ItemKind.Or) { s._errors.Add(OrError); break; }
                if (Unary() is { } x) xs.Add(x);
            }
            return xs.Count switch { 0 => null, 1 => xs[0], _ => new OrNode(xs) };
        }

        private Node? Unary()
        {
            if (_i >= items.Count) return null;
            var it = items[_i];
            if (it.Kind == ItemKind.Not)
            {
                _i++;
                if (_i >= items.Count || Peek is ItemKind.Close or ItemKind.Or) { s._errors.Add("NOT hoặc dấu - cần một điều kiện phía sau (ví dụ -hủy)."); return null; }
                return Unary() is { } x ? new NotNode(x) : null;
            }
            if (it.Kind == ItemKind.Open)
            {
                _i++;
                var inner = And();
                if (Peek == ItemKind.Close) _i++;
                else s._errors.Add("Thiếu dấu đóng ngoặc \")\".");
                if (inner is null) s._errors.Add("Cặp ngoặc () chưa có điều kiện.");
                return inner;
            }
            _i++;
            return it.Kind == ItemKind.Leaf ? it.Node : null;
        }
    }

    /// <summary>Báo lỗi cho người dùng thay vì lặng lẽ bỏ điều kiện (sẽ mở rộng kết quả) hoặc coi nó là từ khóa (sẽ không ra dòng nào).</summary>
    public ListSearch ThrowIfInvalid()
    {
        if (_errors.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", _errors));
        return this;
    }

    /// <summary>
    /// <paramref name="number"/> là số chứng từ nội bộ: từ một, hai ký tự không so với số này vì số nào cũng có năm (gõ "2" sẽ khớp tất cả).
    /// <paramref name="amounts"/> là các cách nêu số tiền của dòng (tiền hàng, tổng thanh toán); một số thỏa mọi điều kiện là khớp.
    /// Riêng "khác" (!=) phải đúng với mọi số của dòng, nếu không dòng có số đó vẫn hiện nhờ số còn lại.
    /// </summary>
    public bool Matches(string number, IEnumerable<string?> texts, params decimal[] amounts) => Matches(new SearchRow(number, texts, amounts));

    /// <summary>Dòng có khớp không; truy vấn có lỗi thì không khớp. Trường kh, tk, vt xét trên dòng chi tiết (<see cref="SearchRow.Lines"/>), dòng thừa hưởng trường của cả chứng từ.</summary>
    public bool Matches(SearchRow row)
    {
        if (_errors.Count > 0) return false;
        if (_root is null) return true;
        var doc = new Doc(VnText.Plain(string.Join(" | ", row.Texts.Where(t => !string.IsNullOrWhiteSpace(t)))), VnText.Plain(row.Number ?? ""), row.Amounts,
            row.Fields ?? SearchRow.NoFields, row.Lines is { Count: > 0 } lines ? lines : [SearchRow.NoFields]);
        return Eval(_root, doc);
    }

    private sealed record Doc(string Text, string Number, IReadOnlyList<decimal> Values, IReadOnlyDictionary<string, IReadOnlyList<string?>> Head, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string?>>> Lines);

    private static bool PureAmount(Node n) => n switch { AmountNode a => a.Op != "!=", AndNode a => a.Xs.All(PureAmount), OrNode o => o.Xs.All(PureAmount), _ => false };
    private static bool PureLine(Node n) => n switch { FieldNode f => f.Field != Number, AndNode a => a.Xs.All(PureLine), OrNode o => o.Xs.All(PureLine), _ => false };
    private static bool OnValue(Node n, decimal v) => n switch { AmountNode a => Holds(a.Op, v, a.Value), AndNode a => a.Xs.All(x => OnValue(x, v)), OrNode o => o.Xs.Any(x => OnValue(x, v)), _ => false };
    private static IEnumerable<string?> Values(IReadOnlyDictionary<string, IReadOnlyList<string?>> fields, string field) => fields.TryGetValue(field, out var v) ? v : [];
    private static bool OnLine(Node n, IReadOnlyDictionary<string, IReadOnlyList<string?>> line, IReadOnlyDictionary<string, IReadOnlyList<string?>> head) => n switch
    {
        FieldNode f => FieldHit(f.Field, f.Value, Values(line, f.Field).Concat(Values(head, f.Field))),
        AndNode a => a.Xs.All(x => OnLine(x, line, head)),
        OrNode o => o.Xs.Any(x => OnLine(x, line, head)),
        _ => false,
    };

    /// <summary>Tài khoản gõ toàn chữ số so theo đầu mã (tk:131 gồm 1311, 1312); còn lại so chữ có chứa.</summary>
    private static bool FieldHit(string field, string value, IEnumerable<string?> values) => values.Any(x =>
    {
        if (string.IsNullOrWhiteSpace(x)) return false;
        var p = VnText.Plain(x);
        return field == Account && value.All(char.IsAsciiDigit) ? p.Split(' ')[0].StartsWith(value, StringComparison.Ordinal) : p.Contains(value, StringComparison.Ordinal);
    });

    private static IEnumerable<Node> Flat(IEnumerable<Node> xs) => xs.SelectMany(x => x is AndNode a ? Flat(a.Xs) : [x]);

    private static bool Eval(Node n, Doc d)
    {
        switch (n)
        {
            case WordNode w: return d.Text.Contains(w.Word, StringComparison.Ordinal) || (w.Word.Length > 2 && d.Number.Contains(w.Word, StringComparison.Ordinal));
            case AmountNode a: return a.Op == "!=" ? d.Values.Count > 0 && d.Values.All(v => v != a.Value) : d.Values.Any(v => Holds(a.Op, v, a.Value));
            case FieldNode f: return f.Field == Number ? FieldHit(Number, f.Value, [d.Number]) : d.Lines.Any(l => OnLine(f, l, d.Head));
            case NotNode x: return !Eval(x.X, d);
            case OrNode o: return o.Xs.Any(x => Eval(x, d));
            case AndNode and:
            {
                // Điều kiện số tiền đứng cạnh nhau phải đúng trên cùng một số; trường kh, tk, vt đứng cạnh nhau phải đúng trên cùng một dòng chứng từ.
                var xs = Flat(and.Xs).ToList();
                var money = xs.Where(PureAmount).ToList();
                var line = xs.Where(x => !PureAmount(x) && PureLine(x)).ToList();
                var rest = xs.Where(x => !PureAmount(x) && !PureLine(x));
                return (money.Count == 0 || d.Values.Any(v => money.All(x => OnValue(x, v))))
                    && (line.Count == 0 || d.Lines.Any(l => line.All(x => OnLine(x, l, d.Head))))
                    && rest.All(x => Eval(x, d));
            }
            default: return false;
        }
    }

    private static bool Holds(string op, decimal v, decimal limit) => op switch { ">" => v > limit, "<" => v < limit, ">=" => v >= limit, "<=" => v <= limit, "!=" => v != limit, _ => v == limit };

    /// <summary>Số mũ của đơn vị; null là đơn vị lạ.</summary>
    private static int? Exponent(string unit) => VnText.Plain(unit) switch
    {
        "" => 0, "k" or "nghin" or "ngan" => 3, "tr" or "m" or "trieu" => 6, "ty" or "ti" or "b" => 9, _ => null,
    };

    /// <summary>null và không lỗi: từ này không phải điều kiện số. Có lỗi: viết giống điều kiện số mà không đọc được. Khoảng "10tr..50tr" thành hai điều kiện.</summary>
    private static List<(string, decimal)>? Amount(string token, out string? error)
    {
        error = null;
        if (RangeToken().Match(token) is { Success: true } r)
        {
            // "10..50tr" có thể là 10 đồng hoặc 10 triệu: không đoán. Số 0 thì đơn vị nào cũng như nhau.
            if (r.Groups[2].Length == 0 != (r.Groups[4].Length == 0) && !IsZero(r.Groups[1].Value) && !IsZero(r.Groups[3].Value))
            {
                error = $"Điều kiện \"{token}\": ghi đơn vị ở cả hai đầu (ví dụ 10tr..50tr).";
                return null;
            }
            if (Read(token, r.Groups[1].Value, r.Groups[2].Value, out error) is not { } low || Read(token, r.Groups[3].Value, r.Groups[4].Value, out error) is not { } high) return null;
            if (low > high) { error = $"Điều kiện \"{token}\": số đầu lớn hơn số cuối."; return null; }
            return [(">=", low), ("<=", high)];
        }
        var m = AmountToken().Match(token);
        if (!m.Success)
        {
            if (LikeAmount().IsMatch(token)) error = $"Điều kiện \"{token}\": không đọc được (ví dụ >=1.500.000, >1,5tr hoặc 10tr..50tr).";
            return null;
        }
        return Read(token, m.Groups[2].Value, m.Groups[3].Value, out error) is { } value ? [(m.Groups[1].Value, value)] : null;
    }

    private static bool IsZero(string number) => number.All(c => c is '0' or '-' or '.' or ',');

    private static decimal? Read(string token, string signed, string unitText, out string? error)
    {
        error = null;
        if (Exponent(unitText) is not { } exp)
        {
            error = $"Điều kiện \"{token}\": đơn vị \"{unitText}\" không rõ, dùng k, nghìn, ngàn, tr, triệu hoặc tỷ.";
            return null;
        }
        var digits = signed.TrimStart('-');
        // Có đơn vị (tr, tỷ) thì "1.125tr" là số lẻ; không có đơn vị thì đọc như ô tiền: dấu chấm nhóm ba (không bắt đầu bằng 0) là ngăn nghìn.
        var number = exp > 0 && SingleDot().IsMatch(digits) ? digits : Canonical(digits);
        if (number is null || !decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            error = $"Điều kiện \"{token}\": số không đúng định dạng (ví dụ =1.500.000 hoặc >1,5tr).";
            return null;
        }
        for (var i = 0; i < exp; i++) value *= 10m;
        if (!MoneyMath.HasAtMostDecimals(value, MaxDecimals))
        {
            error = $"Điều kiện \"{token}\": số tiền chỉ có tối đa {MaxDecimals} chữ số lẻ.";
            return null;
        }
        if (value >= Limit)
        {
            error = $"Điều kiện \"{token}\": số quá lớn, tối đa dưới một triệu tỷ.";
            return null;
        }
        return signed.StartsWith('-') ? -value : value;
    }

    /// <summary>"1.234.567,5" → "1234567.5", "0.500" → "0.500" (là 0,5), "1.500" → "1500"; dạng khác (1.2.3, 12.34,56) → null.</summary>
    private static string? Canonical(string t)
    {
        if (t.Contains(','))
        {
            var c = WithComma().Match(t);
            return c.Success ? c.Groups[1].Value.Replace(".", "") + "." + c.Groups[2].Value : null;
        }
        if (Grouped().IsMatch(t)) return t.Replace(".", "");
        return DigitsOnly().IsMatch(t) ? t : null;
    }

    [GeneratedRegex(@"(-?)(\p{L}+:)?""([^""]*)""|(-?\()|(\))|([^\s()""]+)")] private static partial Regex TokenPattern();
    [GeneratedRegex(@"^-\p{L}")] private static partial Regex NegWord();
    [GeneratedRegex(@"^(\p{L}+):(.*)$")] private static partial Regex FieldToken();
    [GeneratedRegex(@"^(>=|<=|!=|>|<|=)(-?[0-9][0-9.,]*)([\p{L}\p{M}]*)$")] private static partial Regex AmountToken();
    [GeneratedRegex(@"^(-?[0-9][0-9.,]*?)([\p{L}\p{M}]*)\.\.(-?[0-9][0-9.,]*)([\p{L}\p{M}]*)$")] private static partial Regex RangeToken();
    [GeneratedRegex(@"^(?:[<>=]|!=)[<>=!]*[-+.,]*[0-9]")] private static partial Regex LikeAmount();
    [GeneratedRegex(@"^(?:[<>=]|!=)[<>=!]*-?$")] private static partial Regex OnlyOperator();
    [GeneratedRegex(@"^[<>=]*[-+.,]*[0-9]")] private static partial Regex StartsNumber();
    [GeneratedRegex(@"^(?:[<>=!]+-?[0-9][0-9.,]*|-?[0-9][0-9.,]*[\p{L}\p{M}]*\.\.-?[0-9][0-9.,]*)$")] private static partial Regex WithoutUnit();
    [GeneratedRegex(@"^[\p{L}\p{M}]+$")] private static partial Regex LettersOnly();
    [GeneratedRegex(@"^([0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+),([0-9]+)$")] private static partial Regex WithComma();
    [GeneratedRegex(@"^[1-9][0-9]{0,2}(\.[0-9]{3})+$")] private static partial Regex Grouped();
    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?$")] private static partial Regex DigitsOnly();
    [GeneratedRegex(@"^[0-9]+\.[0-9]+$")] private static partial Regex SingleDot();
}
