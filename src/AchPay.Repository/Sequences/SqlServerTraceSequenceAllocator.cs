using System.Data;
using System.Data.Common;
using System.Globalization;
using AchPay.Abstractions.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Sequences;

internal sealed class SqlServerTraceSequenceAllocator : ITraceSequenceAllocator
{
    private const int OdfiPrefixLength = 8;
    private const int MaxRangeCount = 100_000;
    private const string NextValueSql = "SELECT NEXT VALUE FOR [dbo].[SeqAchTraceNumber];";
    private const string GetRangeProcedure = "sys.sp_sequence_get_range";
    private const string QualifiedSequenceName = "dbo.SeqAchTraceNumber";

    private readonly AchPayDbContext _dbContext;

    public SqlServerTraceSequenceAllocator(AchPayDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<long> NextSequenceValueAsync(CancellationToken cancellationToken = default)
    {
        DbConnection connection = _dbContext.Database.GetDbConnection();
        bool shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using DbCommand command = connection.CreateCommand();
            command.CommandText = NextValueSql;
            command.CommandType = CommandType.Text;
            command.Transaction = _dbContext.Database.CurrentTransaction?.GetDbTransaction();

            object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (scalar is null || scalar is DBNull)
            {
                throw new InvalidOperationException("SQL Server sequence returned no value.");
            }

            return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task<IReadOnlyList<long>> NextSequenceRangeAsync(
        int count,
        CancellationToken cancellationToken = default)
    {
        if (count < 1 || count > MaxRangeCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(count),
                count,
                $"Sequence range count must be between 1 and {MaxRangeCount}.");
        }

        DbConnection connection = _dbContext.Database.GetDbConnection();
        bool shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using DbCommand command = connection.CreateCommand();
            command.CommandText = GetRangeProcedure;
            command.CommandType = CommandType.StoredProcedure;
            command.Transaction = _dbContext.Database.CurrentTransaction?.GetDbTransaction();

            SqlParameter sequenceNameParam = new("@sequence_name", SqlDbType.NVarChar, 776)
            {
                Value = QualifiedSequenceName
            };
            SqlParameter rangeSizeParam = new("@range_size", SqlDbType.Int)
            {
                Value = count
            };
            SqlParameter firstValueParam = new("@range_first_value", SqlDbType.Variant)
            {
                Direction = ParameterDirection.Output
            };

            command.Parameters.Add(sequenceNameParam);
            command.Parameters.Add(rangeSizeParam);
            command.Parameters.Add(firstValueParam);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (firstValueParam.Value is null || firstValueParam.Value is DBNull)
            {
                throw new InvalidOperationException("SQL Server sequence range allocation returned no value.");
            }

            long firstValue = Convert.ToInt64(firstValueParam.Value, CultureInfo.InvariantCulture);
            long[] values = new long[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = firstValue + i;
            }

            return values;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task<string> NextTraceNumberAsync(
        string odfiIdentification,
        CancellationToken cancellationToken = default)
    {
        string normalizedOdfi = ValidateOdfiIdentification(odfiIdentification);
        long value = await NextSequenceValueAsync(cancellationToken).ConfigureAwait(false);
        return FormatTraceNumber(normalizedOdfi, value);
    }

    public async Task<IReadOnlyList<string>> NextTraceNumberRangeAsync(
        string odfiIdentification,
        int count,
        CancellationToken cancellationToken = default)
    {
        string normalizedOdfi = ValidateOdfiIdentification(odfiIdentification);
        IReadOnlyList<long> values = await NextSequenceRangeAsync(count, cancellationToken).ConfigureAwait(false);

        string[] traceNumbers = new string[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            traceNumbers[i] = FormatTraceNumber(normalizedOdfi, values[i]);
        }

        return traceNumbers;
    }

    private static string ValidateOdfiIdentification(string odfiIdentification)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(odfiIdentification);
        if (odfiIdentification.Length != OdfiPrefixLength)
        {
            throw new ArgumentException(
                $"ODFI identification must be exactly {OdfiPrefixLength} ASCII digits.",
                nameof(odfiIdentification));
        }

        foreach (char c in odfiIdentification)
        {
            if (!char.IsAsciiDigit(c))
            {
                throw new ArgumentException(
                    $"ODFI identification must be exactly {OdfiPrefixLength} ASCII digits.",
                    nameof(odfiIdentification));
            }
        }

        return odfiIdentification;
    }

    private static string FormatTraceNumber(string odfiIdentification, long sequenceValue)
    {
        if (sequenceValue < 1 || sequenceValue > PersistenceConstants.MaxTraceSequenceValue)
        {
            throw new InvalidOperationException("Allocated trace sequence value is outside the 7-digit NACHA range.");
        }

        return string.Concat(odfiIdentification, sequenceValue.ToString("D7", CultureInfo.InvariantCulture));
    }
}
