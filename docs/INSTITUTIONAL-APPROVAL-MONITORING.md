# Approval operations monitoring — phase 19

A bilingual, live operational queue for the phase-18 administrative workflow. The existing approval feature flag and explicit database opt-in control both surfaces. New migration 019 introduces only a read function/index.

- Metrics are computed from the entire authorized scope (visible requests, pending review/approval, approved/returned/rejected, overdue, and tasks the signed-in actor can actually perform). They are not mock counts. Filters affect the paginated results, not the scope totals.
- A 24-hour informational threshold measures time in the current pending stage (submission time for review, review time for approval). Completed/returned/rejected requests do not age. This is a deliberately chosen pilot monitoring threshold, not a contractual SLA or legal deadline, and does not automatically make decisions.
- Search uses literal case-insensitive subject/policy-code matching; selection by state, all/mine/actionable scope, consistent 25-row pages. Actionable tasks appear first, then overdue/oldest active work. Offset cap 10,000 is explicit.
- Manager sees tenant-wide data; eligible ordinary members see only own, previous-participation or currently actionable requests. No direct runtime access to workflow tables. Status and actual eligibility are evaluated live; the dashboard uses the existing audited decision command with the required revision, rather than bypassing authorization.
- Both workspace sections refresh after an actual decision. No emails, background notifications, external SLA integrations, production accounts or production deployment. No sensitive personal/medical/financial data.
- Signed restricted-login tests exercise aging, literal search, paging, scope isolation and baseline reset. Real browser checks review via the operational queue, filter/search and live metrics.
