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

export interface WorkforceTitle extends JobTitle { grade: string|null; revision: number }
export interface WorkforcePosition { id: string; code: string; unitId: string; jobTitleId: string; active: boolean; revision: number; assigned: boolean; assigneeId: string|null; occupancy: 'vacant'|'occupied'|'review'|'inactive' }
export interface WorkforceTitleInput { code: string; nameAr: string; nameEn: string; grade: string|null; active?: boolean; revision?: number }
export interface WorkforcePositionInput { code: string; unitId: string; jobTitleId: string; active?: boolean; revision?: number }
export interface WorkforceAssignmentInput { assigneeId: string|null; assigned: boolean; revision: number }
export interface WorkforceEvent { id: string; entity: 'title'|'position'; entityId: string; actorId: string|null; action: 'created'|'updated'|'assigned'|'released'; occurredAt: string; before: WorkforceTitle|Omit<WorkforcePosition,'occupancy'>|null; after: WorkforceTitle|Omit<WorkforcePosition,'occupancy'> }
export interface WorkforceSnapshot { snapshotAt: string; canManage: boolean; eventLimit: number; candidateLimit: number; candidateTotal: number; candidates: {userId:string;subject:string}[]; units: Pick<Unit,'id'|'code'|'nameAr'|'nameEn'|'active'>[]; titles: WorkforceTitle[]; positions: WorkforcePosition[]; events: WorkforceEvent[] }

export type ApprovalState='submitted'|'reviewed'|'returned'|'approved'|'rejected'
export type ApprovalDecision=Exclude<ApprovalState,'submitted'>
export interface ApprovalPolicyInput {code:string;nameAr:string;nameEn:string;requesterPositionId:string;reviewerPositionId:string;approverPositionId:string}
export interface ApprovalPolicy extends ApprovalPolicyInput {id:string;active:boolean;revision:number;ready:boolean;canSubmit:boolean}
export interface ApprovalDelegationInput {policyId:string;stage:'review'|'approve';delegateId:string;hours:number}
export interface ApprovalDelegation {id:string;policyId:string;stage:'review'|'approve';principalId:string|null;delegateId:string|null;startsAt:string;endsAt:string;revokedAt:string|null;effective:boolean}
export interface ApprovalRequestInput {policyId:string;subject:string;details:string}
export interface ApprovalRequest extends ApprovalRequestInput {id:string;policyCode:string;policyNameAr:string;policyNameEn:string;state:ApprovalState;revision:number;createdAt:string;reviewedAt:string|null;decidedAt:string|null;reviewNote:string|null;decisionNote:string|null;requesterId:string|null;reviewerId:string|null;approverId:string|null;canReview:boolean;canApprove:boolean}
export interface ApprovalDecisionInput {decision:ApprovalDecision;note:string;revision:number}
export interface ApprovalEvent {id:string;policyId:string;requestId:string|null;delegationId:string|null;actorId:string|null;occurredAt:string;action:'policy_created'|'policy_status'|'delegated'|'revoked'|ApprovalState;before:Record<string,unknown>|null;after:Record<string,unknown>}
export interface ApprovalSnapshot {snapshotAt:string;isManager:boolean;canWrite:boolean;requestLimit:number;eventLimit:number;requestTotal:number;policies:ApprovalPolicy[];positions:{id:string;code:string;assigneeId:string}[];candidates:{userId:string;subject:string}[];requests:ApprovalRequest[];delegations:ApprovalDelegation[];events:ApprovalEvent[]}
export type ApprovalMonitorScope='all'|'actionable'|'mine'
export interface ApprovalMonitorRow {id:string;policyCode:string;subject:string;details:string;state:ApprovalState;revision:number;createdAt:string;stageStartedAt:string|null;ageHours:number|null;overdue:boolean;canReview:boolean;canApprove:boolean;reviewNote:string|null;decisionNote:string|null}
export interface ApprovalMonitorSnapshot {snapshotAt:string;isManager:boolean;canWrite:boolean;pageSize:number;offset:number;thresholdHours:number;filteredTotal:number;metrics:{visibleTotal:number;awaitingReview:number;awaitingApproval:number;approved:number;returned:number;rejected:number;overdue:number;actionable:number};rows:ApprovalMonitorRow[]}
export type ExecutivePeriod=7|30|90
export interface ExecutiveDaily {date:string;submitted:number;reviewed:number;approved:number;returned:number;rejected:number}
export interface ExecutiveSummary {
  snapshotAt:string;periodDays:ExecutivePeriod;startDate:string;timeZone:'UTC';thresholdHours:number
  organization:{activeUnits:number;eligibleMembers:number;activePositions:number;readyPositions:number;unreadyPositions:number;activePolicies:number;blockedPolicies:number}
  queue:{awaitingReview:number;awaitingApproval:number;overdue:number}
  period:{submitted:number;reviewed:number;approved:number;returned:number;rejected:number;closedSample:number;medianClosureHours:number|null}
  daily:ExecutiveDaily[]
}
export type GovernanceRegisterResource='bodies'|'meetings'|'resolutions'|'audit'|'lineage'
export interface RegisterBody {id:string;code:string;kind:'board'|'committee';name_ar:string;name_en:string}
export interface RegisterMeeting {id:string;reference:string;meeting_date:string;title:string;minutes_summary:string}
export interface RegisterResolution {id:string;code:string;title:string;decision_text:string;responsible_unit_id:string;unit_code:string;unit_ar:string;unit_en:string;due_date:string;progress:number;progress_note:string|null;revision:number;overdue:boolean;is_current:boolean;lineage_version:number;root_resolution_id:string;meeting_id:string;revision_kind:'original'|'correction'|'supersession';external_authority_reference:string|null;reason:string|null;recorded_at:string;predecessor_id:string|null;predecessor_code:string|null;successor_id:string|null;successor_code:string|null}
export interface RegisterAudit {id:string;occurred_at:string;action:'resolution_recorded'|'progress_recorded';before_state:{progress?:number;note?:string}|null;after_state:{progress:number;note?:string;revision:number}}
export interface RegisterPage {resource:GovernanceRegisterResource;total:number;offset:number;pageSize:number;canWrite:boolean;canRevise?:boolean;rows:(RegisterBody|RegisterMeeting|RegisterResolution|RegisterAudit)[]}
export interface RegisterBodyInput {code:string;kind:'board'|'committee';nameAr:string;nameEn:string}
export interface RegisterMeetingInput {bodyId:string;code:string;date:string;title:string;summary:string}
export interface RegisterResolutionInput {meetingId:string;unitId:string;code:string;date:string;title:string;summary:string}
export interface RegisterProgressInput {revision:number;progress:number;note:string}
export interface RegisterRevisionInput extends RegisterResolutionInput {expectedLineageVersion:number;expectedRecordVersion:number;kind:'correction'|'supersession';externalAuthorityReference:string;reason:string;confirmed:true}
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
  type WriteInput = RegisterBodyInput | RegisterMeetingInput | RegisterResolutionInput | RegisterProgressInput | RegisterRevisionInput | ApprovalPolicyInput | ApprovalDelegationInput | ApprovalRequestInput | ApprovalDecisionInput | {active:boolean;revision:number} | {revoked:boolean} | WorkforceTitleInput | WorkforcePositionInput | WorkforceAssignmentInput | UnitManagementInput | OrganizationNames | {active: boolean} | {subject: string} | {suspended: boolean} | {userId: string; active: boolean} | {userId: string; profile: RoleProfileKey; active: boolean}
  async function writeResponse(path: string, method: 'POST' | 'PUT', names: WriteInput, signal?: AbortSignal): Promise<Response> {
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
    return response
  }
  async function write(path:string,method:'POST'|'PUT',input:WriteInput,signal?:AbortSignal):Promise<void>{
    await writeResponse(path,method,input,signal)
  }
  // Unlike an ordinary write with no consumed result, a revision is confirmed
  // only after its 201 body has been completely read and its new ID validated.
  // A local timeout is uncertain, not an invitation to automatically retry.
  async function createRevision(path:string,input:RegisterRevisionInput,signal?:AbortSignal):Promise<string>{
    const request=new AbortController()
    const abort=()=>request.abort()
    if(signal?.aborted)abort()
    else signal?.addEventListener('abort',abort,{once:true})
    const timeout=setTimeout(abort,20000)
    try{
      const response=await writeResponse(path,'POST',input,request.signal)
      const created:unknown=await response.json()
      if(typeof created!=='object'||created===null||Object.keys(created).length!==1||!('id' in created)||typeof created.id!=='string')
        throw new Error('Unexpected revision response')
      const id=organizationId(created.id)
      if(id==='00000000-0000-0000-0000-000000000000')throw new Error('Unexpected revision identifier')
      return id
    }finally{
      clearTimeout(timeout)
      signal?.removeEventListener('abort',abort)
    }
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
  function workforce(tenant:string) { return '/api/organizations/'+organizationId(tenant)+'/workforce-management' }
  function approvals(tenant:string){return '/api/organizations/'+organizationId(tenant)+'/approval-workflow'}
  function governanceRegister(tenant:string){return '/api/organizations/'+organizationId(tenant)+'/governance-register'}
  return {
    governanceRegister:(tenant:string,resource:GovernanceRegisterResource,parentId:string|null,offset:number,signal?:AbortSignal)=>{
      const params=new URLSearchParams({resource,offset:String(offset)})
      if(parentId)params.set('parentId',organizationId(parentId))
      return read<RegisterPage>(governanceRegister(tenant)+'?'+params.toString(),signal)
    },
    registerBody:(tenant:string,input:RegisterBodyInput,signal?:AbortSignal)=>write(governanceRegister(tenant)+'/bodies','POST',input,signal),
    registerMeeting:(tenant:string,input:RegisterMeetingInput,signal?:AbortSignal)=>write(governanceRegister(tenant)+'/meetings','POST',input,signal),
    registerResolution:(tenant:string,input:RegisterResolutionInput,signal?:AbortSignal)=>write(governanceRegister(tenant)+'/resolutions','POST',input,signal),
    registerProgress:(tenant:string,id:string,input:RegisterProgressInput,signal?:AbortSignal)=>write(governanceRegister(tenant)+'/resolutions/'+organizationId(id)+'/progress','PUT',input,signal),
    registerRevision:(tenant:string,id:string,input:RegisterRevisionInput,signal?:AbortSignal)=>createRevision(governanceRegister(tenant)+'/resolutions/'+organizationId(id)+'/revisions',input,signal),
    executiveSummary:(tenant:string,days:ExecutivePeriod,signal?:AbortSignal)=>
      read<ExecutiveSummary>('/api/organizations/'+organizationId(tenant)+'/executive-summary?'+new URLSearchParams({days:String(days)}).toString(),signal),
    approvalMonitoring:(tenant:string,scope:ApprovalMonitorScope,state:'all'|ApprovalState,query:string,offset:number,signal?:AbortSignal)=>
      read<ApprovalMonitorSnapshot>(approvals(tenant)+'/monitoring?'+new URLSearchParams({scope,state,query,offset:String(offset)}).toString(),signal),
    approvalWorkflow:(tenant:string,signal?:AbortSignal)=>read<ApprovalSnapshot>(approvals(tenant),signal),
    createApprovalPolicy:(tenant:string,input:ApprovalPolicyInput,signal?:AbortSignal)=>write(approvals(tenant)+'/policies','POST',input,signal),
    setApprovalPolicyStatus:(tenant:string,id:string,active:boolean,revision:number,signal?:AbortSignal)=>write(approvals(tenant)+'/policies/'+organizationId(id)+'/status','PUT',{active,revision},signal),
    createApprovalDelegation:(tenant:string,input:ApprovalDelegationInput,signal?:AbortSignal)=>write(approvals(tenant)+'/delegations','POST',input,signal),
    revokeApprovalDelegation:(tenant:string,id:string,signal?:AbortSignal)=>write(approvals(tenant)+'/delegations/'+organizationId(id)+'/revoke','PUT',{revoked:true},signal),
    submitApprovalRequest:(tenant:string,input:ApprovalRequestInput,signal?:AbortSignal)=>write(approvals(tenant)+'/requests','POST',input,signal),
    decideApprovalRequest:(tenant:string,id:string,input:ApprovalDecisionInput,signal?:AbortSignal)=>write(approvals(tenant)+'/requests/'+organizationId(id)+'/decision','PUT',input,signal),
    workforceManagement: (tenant:string, signal?:AbortSignal) => read<WorkforceSnapshot>(workforce(tenant),signal),
    createJobTitle: (tenant:string, input:WorkforceTitleInput, signal?:AbortSignal) => write(workforce(tenant)+'/job-titles','POST',input,signal),
    updateJobTitle: (tenant:string,id:string,input:WorkforceTitleInput,signal?:AbortSignal) => write(workforce(tenant)+'/job-titles/'+organizationId(id),'PUT',input,signal),
    createPosition: (tenant:string,input:WorkforcePositionInput,signal?:AbortSignal) => write(workforce(tenant)+'/positions','POST',input,signal),
    updatePosition: (tenant:string,id:string,input:WorkforcePositionInput,signal?:AbortSignal) => write(workforce(tenant)+'/positions/'+organizationId(id),'PUT',input,signal),
    setPositionAssignment: (tenant:string,id:string,input:WorkforceAssignmentInput,signal?:AbortSignal) => write(workforce(tenant)+'/positions/'+organizationId(id)+'/assignment','PUT',input,signal),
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
