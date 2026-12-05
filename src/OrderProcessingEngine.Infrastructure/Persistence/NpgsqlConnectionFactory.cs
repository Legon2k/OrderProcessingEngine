using System.Data.Common;
using Npgsql;
using OrderProcessingEngine.Application.Common.Interfaces;

namespace OrderProcessingEngine.Infrastructure.Persistence;

public sealed class NpgsqlConnectionFactory : ISqlConnectionFactory
{
    private readonly NpgsqlDataSource _dataSource;

    public NpgsqlConnectionFactory(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        return await _dataSource.OpenConnectionAsync(cancellationToken);
    }
}
