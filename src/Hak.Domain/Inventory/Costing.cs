using Hak.Domain.Common;

namespace Hak.Domain.Inventory;

/// <summary>
/// A movement already on the ledger, in processing order. Value is null while not yet costed (monthly average).
/// A value-only adjustment has Quantity 0 and AdjustsSequence = the receipt it revalues (purchase price difference).
/// ReversesSequence: dòng đảo của một dòng trước. Đảo phiếu xuất trả hàng về đúng các lớp FIFO đã lấy, đúng thứ tự cũ; đảo phiếu nhập gỡ đúng lớp của phiếu nhập đó, không lấy từ lớp đầu hàng đợi.
/// Averaged: điều chỉnh giá trị ghi lúc kho còn tính bình quân, nên có thể trỏ tới lô mà cách tính FIFO coi là đã xuất hết.
/// </summary>
public sealed record CostedMovement(long Sequence, decimal Quantity, decimal? Value, long? AdjustsSequence = null, long? ReversesSequence = null, bool Averaged = false);

/// <summary>
/// Pure issue-costing calculators (no I/O). They replay the warehouse/item history in processing order,
/// so the result is deterministic and can be re-derived for audit. Rounding: functional-currency decimals,
/// MidpointRounding.AwayFromZero; issuing the whole remaining quantity always takes the whole remaining value,
/// so no rounding residue is ever left in stock.
/// </summary>
public static class CostingCalculator
{
    public sealed record IssueCost(decimal Value, decimal QuantityOnHandBefore, decimal ValueOnHandBefore);

    public static IssueCost Fifo(IEnumerable<CostedMovement> history, decimal issueQty, int decimals)
    {
        RequirePositive(issueQty);
        var layers = BuildFifoLayers(history, decimals);
        var onHandQty = layers.Sum(l => l.Qty);
        var onHandValue = layers.Sum(l => l.Value);
        EnsureAvailable(onHandQty, issueQty);
        return new IssueCost(ConsumeFifo(layers, issueQty, decimals), onHandQty, onHandValue);
    }

    /// <summary>Tổng giá trị các lớp FIFO dựng lại từ lịch sử. Lịch sử có lần xuất theo bình quân thì số này khác giá trị còn trên sổ, vì lần xuất đó không lấy đúng giá của lớp.</summary>
    public static decimal FifoLayerValue(IEnumerable<CostedMovement> history, int decimals) => BuildFifoLayers(history, decimals).Sum(l => l.Value);

    /// <summary>Các lớp nhập mà một lần xuất FIFO lấy ra, cùng phép làm tròn với <see cref="Fifo"/> (tổng giá trị bằng đúng giá xuất).</summary>
    public static IReadOnlyList<(long Sequence, decimal Quantity, decimal Value)> FifoConsumption(IEnumerable<CostedMovement> history, decimal issueQty, int decimals)
    {
        RequirePositive(issueQty);
        var layers = BuildFifoLayers(history, decimals);
        EnsureAvailable(layers.Sum(l => l.Qty), issueQty);
        var before = layers.ToList();
        ConsumeFifo(layers, issueQty, decimals);
        var after = layers.ToDictionary(l => l.Seq);
        return before.Select(l => after.TryGetValue(l.Seq, out var left) ? (l.Seq, l.Qty - left.Qty, l.Value - left.Value) : (l.Seq, l.Qty, l.Value)).Where(l => l.Item2 != 0).ToList();
    }

    public static IssueCost MovingAverage(IEnumerable<CostedMovement> history, decimal issueQty, int decimals)
    {
        RequirePositive(issueQty);
        decimal qty = 0, value = 0;
        foreach (var m in history)
        {
            RequireValued(m);
            qty += m.Quantity;
            value += m.Value!.Value;
        }
        EnsureAvailable(qty, issueQty);
        return new IssueCost(AverageShare(value, qty, issueQty, decimals), qty, value);
    }

    /// <summary>
    /// Monthly weighted average: unit cost = (opening value + period receipt value) / (opening qty + period receipt qty).
    /// Closing value is rounded first and the issues share the rest, distributed by largest remainder, so
    /// opening + receipts − issues = closing holds exactly.
    /// </summary>
    public static IReadOnlyList<decimal> MonthlyAverage(decimal openingQty, decimal openingValue, decimal receiptQty, decimal receiptValue,
        IReadOnlyList<decimal> issueQuantities, int decimals)
    {
        var totalQty = openingQty + receiptQty;
        var totalValue = openingValue + receiptValue;
        var issued = issueQuantities.Sum();
        if (issueQuantities.Any(q => q <= 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng xuất phải lớn hơn 0.");
        EnsureAvailable(totalQty, issued);
        if (issueQuantities.Count == 0) return [];

        var closingQty = totalQty - issued;
        var closingValue = closingQty == 0 ? 0 : MoneyMath.Round(totalValue * closingQty / totalQty, decimals);
        var issueTotal = totalValue - closingValue;

        // Largest-remainder distribution of issueTotal in units of 10^-decimals.
        var unit = 1m / (decimal)Math.Pow(10, decimals);
        var raw = issueQuantities.Select(q => issueTotal * q / issued).ToList();
        var floors = raw.Select(r => Math.Floor(r / unit) * unit).ToList();
        var leftoverUnits = (int)Math.Round((issueTotal - floors.Sum()) / unit);
        foreach (var i in raw.Select((r, i) => (Frac: r - floors[i], i)).OrderByDescending(x => x.Frac).ThenBy(x => x.i).Take(leftoverUnits).Select(x => x.i))
            floors[i] += unit;
        return floors;
    }

    /// <summary>
    /// Đơn giá bình quân tháng của các kho chuyển hàng qua lại: giá của kho nhận phụ thuộc giá của kho xuất và ngược lại, nên giải đồng thời
    /// <c>giá[w] × (lượng[w] + lượng nhận) − Σ lượng nhận từ u × giá[u] = giá trị[w]</c>. Kho không có hàng thì giá bằng 0.
    /// </summary>
    public static IReadOnlyList<decimal> SimultaneousAverage(IReadOnlyList<(decimal Quantity, decimal Value)> own, IReadOnlyList<(int From, int To, decimal Quantity)> flows)
    {
        var n = own.Count;
        var a = new decimal[n, n + 1];
        for (var i = 0; i < n; i++) { a[i, i] = own[i].Quantity; a[i, n] = own[i].Value; }
        foreach (var (from, to, quantity) in flows) { a[to, to] += quantity; a[to, from] -= quantity; }
        for (var c = 0; c < n; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c])) pivot = r;
            if (a[pivot, c] == 0) continue;
            if (pivot != c) for (var k = 0; k <= n; k++) (a[c, k], a[pivot, k]) = (a[pivot, k], a[c, k]);
            for (var r = 0; r < n; r++)
            {
                if (r == c || a[r, c] == 0) continue;
                var ratio = a[r, c] / a[c, c];
                for (var k = c; k <= n; k++) a[r, k] -= ratio * a[c, k];
            }
        }
        return Enumerable.Range(0, n).Select(i => a[i, i] == 0 ? 0 : a[i, n] / a[i, i]).ToList();
    }

    /// <summary>Quantity of a receipt layer still in stock under FIFO (used to split a purchase price difference).</summary>
    public static decimal FifoRemaining(IEnumerable<CostedMovement> history, long receiptSequence, int decimals)
        => BuildFifoLayers(history, decimals).Where(l => l.Seq == receiptSequence).Sum(l => l.Qty);

    /// <summary>
    /// Kho bình quân không giữ lô riêng, nên mỗi lần xuất coi như lấy đều theo tỷ lệ từ mọi lần nhập đang có trong kho (chị chốt 25/12/2026): xuất một nửa tồn thì mỗi phiếu nhập còn một nửa.
    /// Nhờ vậy chênh giá hóa đơn của nhiều phiếu cộng lại đúng bằng giá bình quân tính từ đầu. Làm tròn 4 chữ số như số lượng lưu trữ.
    /// </summary>
    public static decimal AverageRemaining(IEnumerable<(long Sequence, decimal Quantity)> history, long receiptSequence)
    {
        decimal onHand = 0, remaining = 0;
        foreach (var (seq, qty) in history.OrderBy(m => m.Sequence))
        {
            var before = onHand;
            onHand += qty;
            if (seq == receiptSequence) remaining = qty;
            else if (seq > receiptSequence && qty < 0) remaining = onHand <= 0 ? 0 : remaining * onHand / before;
        }
        return MoneyMath.Round(remaining, MoneyMath.StorageScale);
    }

    /// <summary>Kho bình quân: mỗi lần xuất đã lấy bao nhiêu của một phiếu nhập, theo cùng tỷ lệ với <see cref="AverageRemaining"/>.</summary>
    public static IReadOnlyList<(long Sequence, decimal Quantity)> AverageConsumed(IEnumerable<(long Sequence, decimal Quantity)> history, long receiptSequence)
    {
        decimal onHand = 0, remaining = 0;
        var taken = new List<(long, decimal)>();
        foreach (var (seq, qty) in history.OrderBy(m => m.Sequence))
        {
            var before = onHand;
            onHand += qty;
            if (seq == receiptSequence) remaining = qty;
            else if (seq > receiptSequence && qty < 0)
            {
                var left = onHand <= 0 ? 0 : remaining * onHand / before;
                if (remaining - left > 0) taken.Add((seq, remaining - left));
                remaining = left;
            }
        }
        return taken;
    }

    /// <summary>Kho FIFO: mỗi lần xuất đã lấy bao nhiêu của lô nhập này. Lần xuất đã đảo và trả đúng lớp cũ thì không tính.</summary>
    public static IReadOnlyList<(long Sequence, decimal Quantity)> FifoConsumed(IEnumerable<CostedMovement> history, long receiptSequence, int decimals)
    {
        BuildFifoLayers(history, decimals, out var consumed);
        return consumed.Select(x => (x.Key, x.Value.Where(p => p.Seq == receiptSequence).Sum(p => p.Qty))).Where(x => x.Item2 > 0).OrderBy(x => x.Key).ToList();
    }

    private static LinkedList<(long Seq, decimal Qty, decimal Value)> BuildFifoLayers(IEnumerable<CostedMovement> history, int decimals) => BuildFifoLayers(history, decimals, out _);

    private static LinkedList<(long Seq, decimal Qty, decimal Value)> BuildFifoLayers(IEnumerable<CostedMovement> history, int decimals, out Dictionary<long, List<(long Seq, decimal Qty, decimal Value)>> consumed)
    {
        var layers = new LinkedList<(long Seq, decimal Qty, decimal Value)>();
        consumed = [];   // lớp mỗi dòng xuất đã lấy, để trả lại khi đảo
        foreach (var m in history)
        {
            RequireValued(m);
            if (m.Quantity > 0 && m.ReversesSequence is { } issue && consumed.Remove(issue, out var parts) && parts.Sum(p => p.Qty) == m.Quantity)
                RestoreLayers(layers, parts);
            else if (m.Quantity > 0) layers.AddLast((m.Sequence, m.Quantity, m.Value!.Value));
            else if (m.Quantity < 0 && m.ReversesSequence is { } receipt && RemoveLayer(layers, receipt, -m.Quantity)) { }
            else if (m.Quantity < 0) ConsumeFifo(layers, -m.Quantity, decimals, consumed[m.Sequence] = []);
            else
            {
                // Value-only adjustment: lands on the remaining part of its receipt layer.
                var node = layers.First;
                while (node is not null && node.Value.Seq != m.AdjustsSequence) node = node.Next;
                // Ghi lúc kho còn tính bình quân: chênh giá nằm chung trong tồn, không thuộc lớp nào. Nơi gọi so tổng lớp với sổ kho; kho đã hết hàng thì cả hai cùng bằng 0.
                if (node is null && m.Averaged) continue;
                if (node is null || node.Value.Qty == 0)
                    throw new DomainException(ErrorCodes.ValidationFailed, "Điều chỉnh giá trị gắn với lô nhập đã xuất hết; phần này phải vào giá vốn.");
                node.Value = (node.Value.Seq, node.Value.Qty, node.Value.Value + m.Value!.Value);
            }
        }
        return layers;
    }

    /// <summary>Trả các phần một lần xuất đã lấy về đầu hàng đợi, giữ thứ tự cũ; phần của lớp còn dở thì gộp lại vào lớp đó.</summary>
    private static void RestoreLayers(LinkedList<(long Seq, decimal Qty, decimal Value)> layers, IReadOnlyList<(long Seq, decimal Qty, decimal Value)> parts)
    {
        foreach (var p in parts.Reverse())
        {
            if (layers.First is { } first && first.Value.Seq == p.Seq) first.Value = (p.Seq, first.Value.Qty + p.Qty, first.Value.Value + p.Value);
            else layers.AddFirst(p);
        }
    }

    /// <summary>Gỡ lớp của phiếu nhập bị đảo. Chỉ gỡ khi lớp còn nguyên lượng; nếu không thì trả false để xử lý như một lần xuất.</summary>
    private static bool RemoveLayer(LinkedList<(long Seq, decimal Qty, decimal Value)> layers, long sequence, decimal quantity)
    {
        for (var node = layers.First; node is not null; node = node.Next)
            if (node.Value.Seq == sequence && node.Value.Qty == quantity) { layers.Remove(node); return true; }
        return false;
    }

    private static decimal ConsumeFifo(LinkedList<(long Seq, decimal Qty, decimal Value)> layers, decimal qty, int decimals, List<(long Seq, decimal Qty, decimal Value)>? taken = null)
    {
        decimal cost = 0;
        while (qty > 0)
        {
            var first = layers.First ?? throw new DomainException(ErrorCodes.InsufficientStock, "Lịch sử kho bị xuất âm.");
            var (seq, lq, lv) = first.Value;
            if (lq <= qty)
            {
                cost += lv;
                taken?.Add((seq, lq, lv));
                qty -= lq;
                layers.RemoveFirst();
            }
            else
            {
                var part = MoneyMath.Round(lv * qty / lq, decimals);
                cost += part;
                taken?.Add((seq, qty, part));
                first.Value = (seq, lq - qty, lv - part);
                qty = 0;
            }
        }
        return cost;
    }

    private static decimal AverageShare(decimal value, decimal qty, decimal issueQty, int decimals)
        => issueQty == qty ? value : MoneyMath.Round(value * issueQty / qty, decimals);

    private static void EnsureAvailable(decimal onHand, decimal needed)
    {
        if (needed > onHand)
            throw new DomainException(ErrorCodes.InsufficientStock, $"Không đủ tồn kho: cần {needed}, hiện có {onHand}.");
    }

    private static void RequirePositive(decimal q)
    {
        if (q <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng xuất phải lớn hơn 0.");
    }

    private static void RequireValued(CostedMovement m)
    {
        if (m.Value is null)
            throw new DomainException(ErrorCodes.CostingPending, "Có nghiệp vụ kho chưa được tính giá; chạy tính giá các kỳ trước.");
    }
}
