using System.Globalization;
using AchPay.Abstractions.Persistence;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryTraceSequenceAllocator : ITraceSequenceAllocator
{
    private long _next;

    public Task<long> NextSequenceValueAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Interlocked.Increment(ref _next));

    public Task<IReadOnlyList<long>> NextSequenceRangeAsync(int count, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        long end = Interlocked.Add(ref _next, count);
        long start = end - count + 1;
        long[] values = new long[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = start + i;
        }

        return Task.FromResult<IReadOnlyList<long>>(values);
    }

    public async Task<string> NextTraceNumberAsync(string odfiIdentification, CancellationToken cancellationToken = default)
        => string.Concat(odfiIdentification, (await NextSequenceValueAsync(cancellationToken)).ToString("D7", CultureInfo.InvariantCulture));

    public async Task<IReadOnlyList<string>> NextTraceNumberRangeAsync(string odfiIdentification, int count, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<long> values = await NextSequenceRangeAsync(count, cancellationToken);
        return values.Select(v => string.Concat(odfiIdentification, v.ToString("D7", CultureInfo.InvariantCulture))).ToArray();
    }
}
