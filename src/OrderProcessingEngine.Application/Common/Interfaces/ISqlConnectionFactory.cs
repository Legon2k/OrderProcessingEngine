using System.Data.Common;

namespace OrderProcessingEngine.Application.Common.Interfaces;

public interface ISqlConnectionFactory
{
    ValueTask<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);
}
