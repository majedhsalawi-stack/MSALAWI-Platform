export interface Organization { id: string; nameAr: string; nameEn: string }
export interface PlatformOrganization extends Organization { active: boolean }
export interface PlatformCapabilities { canCreate: boolean; canUpdate: boolean; canSetStatus: boolean }
export interface PlatformUser { id: string; subject: string; suspended: boolean; protected: boolean }
export interface PlatformManagerState { userId: string|null; subject: string|null; occupied: boolean; canManage: boolean }
export interface GovernanceRole { roleId: string; name: string; active: boolean }
export interface GovernanceMember { userId: string; subject: string; accountSuspended: boolean; membershipActive: boolean; managerActive: boolean; roles: GovernanceRole[]; effectivePermissions: string[] }
export interface GovernanceEvent { id: string; occurredAt: string; role: 'manager'|'staff'|'structure'|'workforce'; targetId: string; actorScope: 'central'|'local'; actorId: string|null; oldActive: boolean|null; newActive: boolean; membershipCreated: boolean }
export interface GovernanceSnapshot { snapshotAt: string; pageSize: number; memberOffset: number; eventOffset: number; memberTotal: number; eventTotal: number; members: GovernanceMember[]; events: GovernanceEvent[] }

export type RoleProfileKey = 'structure' | 'workforce'
export interface OrganizationRoleProfile { key: RoleProfileKey; permissions: string[] }
export interface OrganizationProfileAssignment { userId: string; subject: string; profile: RoleProfileKey; active: boolean; accountSuspended: boolean; membershipActive: boolean; canChange: boolean }
export interface OrganizationProfileState { canManage: boolean; profiles: OrganizationRoleProfile[]; assignments: OrganizationProfileAssignment[] }

export interface OrganizationStaffMember { userId: string; subject: string; active: boolean; accountSuspended: boolean; membershipActive: boolean; canChange: boolean }
export interface OrganizationStaffState { canManage: boolean; members: OrganizationStaffMember[] }
export interface PlatformUserCapabilities { canCreate: boolean; canSetStatus: boolean }
export interface OrganizationNames { nameAr: string; nameEn: string }
export interface Unit { id: string; parentId: string | null; code: string; nameAr: string; nameEn: string; unitType: string; active: boolean }
export interface ManagedUnit extends Unit { revision: number }
export interface UnitManagementInput { parentId: string|null; code: string; nameAr: string; nameEn: string; unitType: string; active?: boolean; revision?: number }
export interface UnitAuditEvent { id: string; unitId: string; actorId: string|null; occurredAt: string; action: 'created'|'updated'; before: ManagedUnit|null; after: ManagedUnit }
export interface UnitManagementSnapshot { snapshotAt: string; canManage: boolean; eventLimit: number; units: ManagedUnit[]; events: UnitAuditEvent[] }
export interface JobTitle { id: string; code: string; nameAr: string; nameEn: string; active: boolean }
export interface Position { id: string; unitId: string; jobTitleId: string; code: string; titleAr: string; titleEn: string; active: boolean }

export class ApiError extends Error {
  constructor(public readonly status: number) { super('API request failed: ' + status) }
}

// Same-origin only. The caller supplies a short-lived token from a future OIDC adapter.
// Tokens are not persisted, logged, or placed in URLs.
export function createInstitutionalClient(getToken: () => Promise<string>) {
  async function read<T>(path: string, signal?: AbortSignal): Promise<T> {
    const token = await getToken()
    if (!token.trim()) throw new ApiError(401)
    const response = await fetch(path, {
      method: 'GET',
      headers: { Accept: 'application/json', Authorization: 'Bearer ' + token },
      cache: 'no-store',
      credentials: 'omit',
      redirect: 'error',
      signal
    })
    if (!response.ok) throw new ApiError(response.status)
    return await response.json() as T
  }
  async function write(path: string, method: 'POST' | 'PUT', names: UnitManagementInput | OrganizationNames | {active: boolean} | {subject: string} | {suspended: boolean} | {userId: string; active: boolean} | {userId: string; profile: RoleProfileKey; active: boolean}, signal?: AbortSignal): Promise<void> {
    const token = await getToken()
    if (!token.trim()) throw new ApiError(401)
    const response = await fetch(path, {
      method,
      headers: { Accept: 'application/json', 'Content-Type': 'application/json', Authorization: 'Bearer ' + token },
      body: JSON.stringify(names),
      cache: 'no-store', credentials: 'omit', redirect: 'error', signal
    })
    if (!response.ok) throw new ApiError(response.status)
    if (response.status !== (method === 'POST' ? 201 : 204)) throw new Error('Unexpected write response')
  }
  function organizationId(id: string) {
    if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id))
      throw new Error('Invalid organization identifier')
    return id
  }
  function directory(tenant: string, resource: 'units' | 'job-titles' | 'positions') {
    if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(tenant))
      throw new Error('Invalid organization identifier')
    return '/api/organizations/' + tenant + '/' + resource
  }
  return {
    unitManagement: (tenant: string, signal?: AbortSignal) => read<UnitManagementSnapshot>('/api/organizations/'+organizationId(tenant)+'/unit-management',signal),
    createUnit: (tenant: string, input: UnitManagementInput, signal?: AbortSignal) => write('/api/organizations/'+organizationId(tenant)+'/unit-management','POST',input,signal),
    updateUnit: (tenant: string, id: string, input: UnitManagementInput, signal?: AbortSignal) => write('/api/organizations/'+organizationId(tenant)+'/unit-management/'+organizationId(id),'PUT',input,signal),
    governance: (tenant: string, memberId: string, memberOffset: number, eventOffset: number, signal?: AbortSignal) => {
      const query = new URLSearchParams({memberOffset:String(memberOffset),eventOffset:String(eventOffset)})
      if(memberId)query.set('memberId',organizationId(memberId))
      return read<GovernanceSnapshot>('/api/organizations/'+organizationId(tenant)+'/governance?'+query.toString(),signal)
    },
    roleProfiles: (tenant: string, signal?: AbortSignal) => read<OrganizationProfileState>('/api/organizations/' + organizationId(tenant) + '/role-profiles', signal),
    setRoleProfile: (tenant: string, userId: string, profile: RoleProfileKey, active: boolean, signal?: AbortSignal) =>
      write('/api/organizations/' + organizationId(tenant) + '/role-profiles', 'PUT', {userId:organizationId(userId),profile,active}, signal),
    organizationStaff: (tenant: string, signal?: AbortSignal) => read<OrganizationStaffState>('/api/organizations/' + organizationId(tenant) + '/staff', signal),
    setOrganizationStaff: (tenant: string, userId: string, active: boolean, signal?: AbortSignal) =>
      write('/api/organizations/' + organizationId(tenant) + '/staff', 'PUT', {userId:organizationId(userId),active}, signal),
    platformManager: (tenant: string, signal?: AbortSignal) => read<PlatformManagerState>('/api/platform/organizations/' + organizationId(tenant) + '/manager', signal),
    setPlatformManager: (tenant: string, userId: string, active: boolean, signal?: AbortSignal) =>
      write('/api/platform/organizations/' + organizationId(tenant) + '/manager', 'PUT', {userId:organizationId(userId),active}, signal),
    platformUsers: (signal?: AbortSignal) => read<PlatformUser[]>('/api/platform/users', signal),
    platformUserCapabilities: (signal?: AbortSignal) => read<PlatformUserCapabilities>('/api/platform/users/capabilities', signal),
    registerPlatformUser: (subject: string, signal?: AbortSignal) => write('/api/platform/users', 'POST', {subject}, signal),
    setPlatformUserStatus: (id: string, suspended: boolean, signal?: AbortSignal) =>
      write('/api/platform/users/' + organizationId(id) + '/status', 'PUT', {suspended}, signal),
    platformCapabilities: (signal?: AbortSignal) => read<PlatformCapabilities>('/api/platform/organizations/capabilities', signal),
    createPlatformOrganization: (names: OrganizationNames, signal?: AbortSignal) =>
      write('/api/platform/organizations', 'POST', names, signal),
    updatePlatformOrganization: (id: string, names: OrganizationNames, signal?: AbortSignal) =>
      write('/api/platform/organizations/' + organizationId(id), 'PUT', names, signal),
    setPlatformOrganizationStatus: (id: string, active: boolean, signal?: AbortSignal) =>
      write('/api/platform/organizations/' + organizationId(id) + '/status', 'PUT', {active}, signal),
    platformOrganizations: (signal?: AbortSignal) => read<PlatformOrganization[]>('/api/platform/organizations', signal),
    organizations: (signal?: AbortSignal) => read<Organization[]>('/api/organizations', signal),
    units: (tenant: string, signal?: AbortSignal) => read<Unit[]>(directory(tenant, 'units'), signal),
    jobTitles: (tenant: string, signal?: AbortSignal) => read<JobTitle[]>(directory(tenant, 'job-titles'), signal),
    positions: (tenant: string, signal?: AbortSignal) => read<Position[]>(directory(tenant, 'positions'), signal)
  }
}
