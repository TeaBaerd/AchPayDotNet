using AchPay.Abstractions.Pagination;
using AchPay.Repository.Pagination;

namespace AchPay.Repository.Tests;

public sealed class KeysetCursorCodecTests
{
    private readonly KeysetCursorCodec _codec = new();

    [Fact]
    public void EncodeAndTryDecode_RoundTripsUtcCursorAsUrlSafeToken()
    {
        KeysetCursor original = new(
            new DateTimeOffset(2026, 12, 22, 18, 30, 45, 123, TimeSpan.Zero).AddTicks(4567),
            Guid.NewGuid());

        string encoded = _codec.Encode(original);

        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
        Assert.DoesNotContain('=', encoded);

        bool ok = _codec.TryDecode(encoded, out KeysetCursor? decoded);
        Assert.True(ok);
        Assert.NotNull(decoded);
        Assert.Equal(TimeSpan.Zero, decoded.CreatedAtUtc.Offset);
        Assert.Equal(original, decoded);
    }

    [Fact]
    public void Encode_NonUtcTimestamp_ThrowsArgumentException()
    {
        KeysetCursor nonUtc = new(
            new DateTimeOffset(2026, 12, 22, 18, 30, 45, TimeSpan.FromHours(-5)),
            Guid.NewGuid());

        Assert.Throws<ArgumentException>(() => _codec.Encode(nonUtc));
    }

    [Fact]
    public void Encode_EmptyGuid_ThrowsArgumentException()
    {
        KeysetCursor invalid = new(DateTimeOffset.UtcNow, Guid.Empty);
        Assert.Throws<ArgumentException>(() => _codec.Encode(invalid));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!not-base64url!!!")]
    [InlineData("YWJj")]
    public void TryDecode_InvalidCursor_ReturnsFalse(string? rawCursor)
    {
        bool ok = _codec.TryDecode(rawCursor, out KeysetCursor? decoded);

        Assert.False(ok);
        Assert.Null(decoded);
    }

    [Fact]
    public void TryDecode_OverLengthCursor_ReturnsFalse()
    {
        string oversized = new('A', PaginationDefaults.MaxCursorLength + 1);

        bool ok = _codec.TryDecode(oversized, out KeysetCursor? decoded);

        Assert.False(ok);
        Assert.Null(decoded);
    }
}
