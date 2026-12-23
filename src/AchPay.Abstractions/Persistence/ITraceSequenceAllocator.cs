namespace AchPay.Abstractions.Persistence;

public interface ITraceSequenceAllocator
{
    Task<long> NextSequenceValueAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> NextSequenceRangeAsync(int count, CancellationToken cancellationToken = default);

    Task<string> NextTraceNumberAsync(string odfiIdentification, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> NextTraceNumberRangeAsync(
        string odfiIdentification,
        int count,
        CancellationToken cancellationToken = default);
}
