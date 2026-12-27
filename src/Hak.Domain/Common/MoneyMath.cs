namespace Hak.Domain.Common;

/// <summary>
/// Decimal-only money arithmetic. Storage precision is 4 decimals (docs/02 ADR-05);
/// display/posting precision comes from the currency (VND = 0).
/// </summary>
public static class MoneyMath
{
    public const int StorageScale = 4;
    public const int RateScale = 6;
    public const decimal StorageFactor = 10_000m;

    public static decimal Round(decimal value, int decimals, MidpointRounding mode = MidpointRounding.AwayFromZero)
        => Math.Round(value, decimals, mode);

    /// <summary>True when <paramref name="value"/> has no more than <paramref name="decimals"/> fractional digits.</summary>
    public static bool HasAtMostDecimals(decimal value, int decimals)
        => Math.Round(value, decimals, MidpointRounding.ToZero) == value;

    /// <summary>Functional amount = round(foreign amount × rate, functional currency decimals).</summary>
    public static decimal Convert(decimal foreignAmount, decimal rate, int functionalDecimals,
        MidpointRounding mode = MidpointRounding.AwayFromZero)
    {
        if (!HasAtMostDecimals(rate, RateScale))
            throw new DomainException(ErrorCodes.AmountPrecision, $"Tỷ giá {rate} vượt quá {RateScale} chữ số thập phân.");
        return Round(foreignAmount * rate, functionalDecimals, mode);
    }

    /// <summary>
    /// Dòng ngoại tệ hợp lệ khi số quy đổi bằng nguyên tệ × tỷ giá đã làm tròn, hoặc tỷ giá chính là thương số quy đổi ÷ nguyên tệ làm tròn 6 chữ số. Trường hợp sau chỉ cần cho
    /// số nguyên tệ rất lớn (từ khoảng 1 triệu đơn vị với tiền hạch toán không có số lẻ): bước nhỏ nhất của tỷ giá khi đó làm số quy đổi nhảy hơn 1 đồng, nên giá trị ghi sổ
    /// bình quân của khoản đó không có tỷ giá 6 chữ số nào nhân ra đúng. Tỷ giá vẫn do số quy đổi quyết định, không chọn tùy ý được; chênh lệch tối đa nửa bước tỷ giá × nguyên tệ.
    /// </summary>
    public static bool ConvertsTo(decimal foreignAmount, decimal rate, decimal amount, int functionalDecimals)
        => Convert(foreignAmount, rate, functionalDecimals) == amount
           || (foreignAmount > 0 && amount > 0 && rate == Round(amount / foreignAmount, RateScale));

    /// <summary>Scaled integer used for SQLite storage. Throws rather than silently truncating.</summary>
    public static long ToStorage(decimal value)
    {
        if (!HasAtMostDecimals(value, StorageScale))
            throw new DomainException(ErrorCodes.AmountPrecision, $"Giá trị {value} vượt quá {StorageScale} chữ số thập phân lưu trữ.");
        return decimal.ToInt64(value * StorageFactor);
    }

    public static decimal FromStorage(long scaled) => scaled / StorageFactor;
}
