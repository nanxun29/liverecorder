using System.Data;
using System.Data.Common;
using LiveRecorder.Application.Abstractions.Recording;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Persistence;

public sealed class PostgresRecordingStartLock : IRecordingStartLock
{
    private readonly LiveRecorderDbContext _dbContext;

    public PostgresRecordingStartLock(LiveRecorderDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IAsyncDisposable> AcquireAsync(Guid liveRoomId, CancellationToken cancellationToken = default)
    {
        var connection = _dbContext.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var lockKey = BitConverter.ToInt64(liveRoomId.ToByteArray(), 0);
        await ExecuteAsync(connection, "SELECT pg_advisory_lock(@key)", lockKey, cancellationToken);
        return new Lease(connection, lockKey, openedHere);
    }

    private static async Task ExecuteAsync(
        DbConnection connection,
        string commandText,
        long lockKey,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "key";
        parameter.Value = lockKey;
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed class Lease : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly long _lockKey;
        private readonly bool _closeConnection;
        private int _disposed;

        public Lease(DbConnection connection, long lockKey, bool closeConnection)
        {
            _connection = connection;
            _lockKey = lockKey;
            _closeConnection = closeConnection;
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await ExecuteAsync(_connection, "SELECT pg_advisory_unlock(@key)", _lockKey, CancellationToken.None);
            }
            finally
            {
                if (_closeConnection)
                {
                    await _connection.CloseAsync();
                }
            }
        }
    }
}
