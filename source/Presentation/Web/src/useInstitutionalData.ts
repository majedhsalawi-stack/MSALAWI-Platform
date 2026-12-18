import { useEffect, useState } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { Organization, Unit, JobTitle, Position } from './institutionalApi'

type Client = ReturnType<typeof createInstitutionalClient>
type State<T> = { status: 'loading' } | { status: 'ready'; data: T } |
  { status: 'unauthorized' | 'forbidden' | 'error' }
type Directory = Unit[] | JobTitle[] | Position[]
type Resource = 'units' | 'jobTitles' | 'positions'

function failure(error: unknown): State<never> {
  return { status: error instanceof ApiError && error.status === 401 ? 'unauthorized' :
    error instanceof ApiError && error.status === 403 ? 'forbidden' : 'error' }
}

export function useOrganizations(client: Client) {
  const [snapshot, setSnapshot] = useState<{ client: Client; state: State<Organization[]> }>({ client, state: { status: 'loading' } })
  useEffect(() => {
    const controller = new AbortController()
    setSnapshot({ client, state: { status: 'loading' } })
    client.organizations(controller.signal).then(data => {
      if (!controller.signal.aborted) setSnapshot({ client, state: { status: 'ready', data } })
    }).catch(error => {
      if (!controller.signal.aborted) setSnapshot({ client, state: failure(error) })
    })
    return () => controller.abort()
  }, [client])
  return snapshot.client === client ? snapshot.state : { status: 'loading' } as const
}

export function useDirectory(client: Client, tenant: string, resource: Resource) {
  const [snapshot, setSnapshot] = useState<{ client: Client; tenant: string; resource: Resource; state: State<Directory> }>({ client, tenant, resource, state: { status: 'loading' } })
  useEffect(() => {
    const controller = new AbortController()
    const publish = (state: State<Directory>) => {
      if (!controller.signal.aborted) setSnapshot({ client, tenant, resource, state })
    }
    publish({ status: 'loading' })
    client[resource](tenant, controller.signal).then(data => publish({ status: 'ready', data }))
      .catch(error => publish(failure(error)))
    return () => controller.abort()
  }, [client, tenant, resource])
  // Never render the previous organization's rows while a new request is pending.
  return snapshot.client === client && snapshot.tenant === tenant && snapshot.resource === resource
    ? snapshot.state : { status: 'loading' } as const
}
