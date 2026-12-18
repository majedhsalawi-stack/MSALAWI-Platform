using Microsoft.EntityFrameworkCore;
using MSALAWI.Application;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Shared;
using MSALAWI.Shared.Auditing;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class EfPersonRepository(MsalawiDbContext dbContext, IActorContext actorContext) : IPersonRepository
{
    public async Task AddAsync(Person person, CancellationToken cancellationToken)
    {
        if (person.TenantId != dbContext.CurrentTenant)
            throw new UnauthorizedAccessException("Cross-tenant write denied.");
        var audit = AuditEvent.Record(person.TenantId, "person.created", "person",
            person.Id.ToString(), actorContext.RequireActorId());
        await dbContext.People.AddAsync(person, cancellationToken);
        await dbContext.AuditEvents.AddAsync(audit, cancellationToken);
        // A single relational SaveChanges commits both inserts atomically.
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<Person?> GetAsync(EntityId id, CancellationToken cancellationToken)
    {
        var tenant = dbContext.CurrentTenant;
        return dbContext.People.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == tenant && x.Id == id, cancellationToken);
    }
}
