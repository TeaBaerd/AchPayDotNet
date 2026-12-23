using System.Data;
using System.Data.Common;
using System.Globalization;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Concurrency;

internal sealed class SqlServerAdvisoryLockProvider : IAdvisoryLockProvider
{
    private const int MaxResourceNameLength = 255;
    private const string GetAppLockProcedure = "sys.sp_getapplock";
    private const string ExclusiveMode = "Exclusive";
    private const string TransactionOwner = "Transaction";

    private readonly AchPayDbContext _dbContext;

    public SqlServerAdvisoryLockProvider(AchPayDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<bool> TryAcquireTransactionLockAsync(
        string resourceName,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        if (resourceName.Length > MaxResourceNameLength)
        {
            throw new ArgumentException(
                $"Advisory lock resource name must be {MaxResourceNameLength} characters or fewer.",
                nameof(resourceName));
        }

        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Lock timeout cannot be negative.");
        }

        IDbContextTransaction transaction = _dbContext.Database.CurrentTransaction
            ?? throw new InvalidOperationException("An active database transaction is required to acquire a transaction-scoped advisory lock.");

        long totalMs = (long)Math.Ceiling(timeout.TotalMilliseconds);
        int timeoutMs = totalMs > int.MaxValue ? int.MaxValue : (int)totalMs;

        DbConnection connection = _dbContext.Database.GetDbConnection();
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = GetAppLockProcedure;
        command.CommandType = CommandType.StoredProcedure;
        command.Transaction = transaction.GetDbTransaction();

        command.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, MaxResourceNameLength)
        {
            Value = resourceName
        });
        command.Parameters.Add(new SqlParameter("@LockMode", SqlDbType.VarChar, 32)
        {
            Value = ExclusiveMode
        });
        command.Parameters.Add(new SqlParameter("@LockOwner", SqlDbType.VarChar, 32)
        {
            Value = TransactionOwner
        });
        command.Parameters.Add(new SqlParameter("@LockTimeout", SqlDbType.Int)
        {
            Value = timeoutMs
        });

        SqlParameter returnValue = new("@RETURN_VALUE", SqlDbType.Int)
        {
            Direction = ParameterDirection.ReturnValue
        };
        command.Parameters.Add(returnValue);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        int resultCode = Convert.ToInt32(returnValue.Value, CultureInfo.InvariantCulture);
        return resultCode switch
        {
            >= 0 => true,
            -1 => false,
            _ => throw new InvalidOperationException($"SQL Server sp_getapplock failed with result code {resultCode}.")
        };
    }

    public async Task AcquireTransactionLockAsync(
        string resourceName,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        bool acquired = await TryAcquireTransactionLockAsync(resourceName, timeout, cancellationToken)
            .ConfigureAwait(false);

        if (!acquired)
        {
            throw new DomainConflictException("Could not acquire exclusive concurrency lock within the allowed timeout.");
        }
    }
}
