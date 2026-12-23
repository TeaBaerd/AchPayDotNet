using System.Buffers.Text;
using System.Globalization;
using System.Text;
using AchPay.Abstractions.Pagination;

namespace AchPay.Repository.Pagination;

internal sealed class KeysetCursorCodec : IKeysetCursorCodec
{
    public string Encode(KeysetCursor cursor)
    {
        ArgumentNullException.ThrowIfNull(cursor);

        if (cursor.CreatedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Cursor timestamp must be UTC (offset +00:00).", nameof(cursor));
        }

        if (cursor.Id == Guid.Empty)
        {
            throw new ArgumentException("Cursor ID cannot be empty.", nameof(cursor));
        }

        string raw = string.Concat(
            cursor.CreatedAtUtc.UtcTicks.ToString("D", CultureInfo.InvariantCulture),
            "|",
            cursor.Id.ToString("N", CultureInfo.InvariantCulture));

        byte[] utf8 = Encoding.UTF8.GetBytes(raw);
        return Base64Url.EncodeToString(utf8);
    }

    public bool TryDecode(string? cursor, out KeysetCursor? decoded)
    {
        decoded = null;
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > PaginationDefaults.MaxCursorLength)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(cursor);
        }
        catch (FormatException)
        {
            return false;
        }

        string raw = Encoding.UTF8.GetString(bytes);
        int separatorIndex = raw.IndexOf('|', StringComparison.Ordinal);
        if (separatorIndex <= 0 || separatorIndex != raw.LastIndexOf('|'))
        {
            return false;
        }

        ReadOnlySpan<char> ticksSpan = raw.AsSpan(0, separatorIndex);
        ReadOnlySpan<char> idSpan = raw.AsSpan(separatorIndex + 1);

        if (!long.TryParse(ticksSpan, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks))
        {
            return false;
        }

        if (ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return false;
        }

        if (!Guid.TryParseExact(idSpan, "N", out Guid id) || id == Guid.Empty)
        {
            return false;
        }

        decoded = new KeysetCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return true;
    }
}
