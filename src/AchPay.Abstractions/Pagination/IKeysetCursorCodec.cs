namespace AchPay.Abstractions.Pagination;

public interface IKeysetCursorCodec
{
    string Encode(KeysetCursor cursor);

    bool TryDecode(string? cursor, out KeysetCursor? decoded);
}
