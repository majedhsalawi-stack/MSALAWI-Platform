using System.Collections.Concurrent;
using MSALAWI.Application;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Shared;
using MSALAWI.Shared.Tenancy;

namespace MSALAWI.Infrastructure;

public sealed class InMemoryPersonRepository(ITenantContext tenantContext) : IPersonRepository
{
    private readonly ConcurrentDictionary<(TenantId, EntityId), Person> _people = new();

    public Task AddAsync(Person person, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = TenantId.From(tenantContext.RequireTenant().Value);
        if (person.TenantId != tenant)
            throw new UnauthorizedAccessException("Cross-tenant write denied.");
        if (!_people.TryAdd((tenant, person.Id), person))
            throw new InvalidOperationException("Person already exists.");
        return Task.CompletedTask;
    }

    public Task<Person?> GetAsync(EntityId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = TenantId.From(tenantContext.RequireTenant().Value);
        _people.TryGetValue((tenant, id), out var person);
        return Task.FromResult(person);
    }
}
