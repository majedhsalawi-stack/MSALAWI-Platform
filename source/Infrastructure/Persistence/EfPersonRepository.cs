using Microsoft.EntityFrameworkCore;
using MSALAWI.Application;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Shared;

namespace MSALAWI.Infrastructure.Persistence;

public sealed class EfPersonRepository(MsalawiDbContext dbContext) : IPersonRepository
{
    public async Task AddAsync(Person person, CancellationToken cancellationToken)
    {
        if (person.TenantId != dbContext.CurrentTenant)
            throw new UnauthorizedAccessException("Cross-tenant write denied.");
        await dbContext.People.AddAsync(person, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<Person?> GetAsync(EntityId id, CancellationToken cancellationToken)
    {
        var tenant = dbContext.CurrentTenant;
        return dbContext.People.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == tenant && x.Id == id, cancellationToken);
    }
}
