using Microsoft.EntityFrameworkCore;

namespace VyshMarket.Common;

public interface IOutboxDbContext
{
    DbSet<OutboxMessage> OutboxMessages { get; }
}