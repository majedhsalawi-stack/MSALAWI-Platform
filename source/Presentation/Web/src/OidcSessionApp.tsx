import { useEffect, useState } from 'react'
import type { UserManager, User } from 'oidc-client-ts'
import { SessionPortal } from './SessionPortal'
import type { Session } from './SessionPortal'

// Mount once per manager. The bootstrap promise is shared across StrictMode effects.
export function createSessionBootstrap(manager: UserManager) {
  return async () => {
    if (window.location.pathname === '/auth/callback') {
      try { return await manager.signinRedirectCallback() }
      finally { window.history.replaceState(null, '', '/') }
    }
    return await manager.getUser()
  }
}

export function OidcSessionApp({manager, bootstrap}: {manager: UserManager; bootstrap: Promise<User | null>}) {
  const [session, setSession] = useState<Session>({status: 'loading'})
  useEffect(() => {
    let active = true
    let revision = 0
    const clear = () => { revision++; if (active) setSession({status: 'anonymous'}) }
    const accept = (user: User | null) => {
      revision++
      if (!active) return
      if (!user || user.expired || !user.access_token) { setSession({status: 'anonymous'}); return }
      const sessionId = crypto.randomUUID()
      const token = user.access_token
      setSession({status: 'authenticated', sessionId, getAccessToken: async () => {
        const current = await manager.getUser()
        if (!current || current.expired || current.access_token !== token) throw new Error('Session unavailable')
        return current.access_token
      }})
    }
    manager.events.addUserLoaded(accept)
    manager.events.addUserUnloaded(clear)
    manager.events.addAccessTokenExpired(clear)
    const initial = revision
    bootstrap.then(user => { if (active && revision === initial) accept(user) })
      .catch(() => { if (active && revision === initial) setSession({status: 'error'}) })
    return () => {
      active = false
      manager.events.removeUserLoaded(accept)
      manager.events.removeUserUnloaded(clear)
      manager.events.removeAccessTokenExpired(clear)
    }
  }, [manager, bootstrap])
  const signIn = () => {
    setSession({status: 'loading'})
    void manager.signinRedirect().catch(() => setSession({status: 'error'}))
  }
  const signOut = () => {
    setSession({status: 'anonymous'})
    void (async () => {
      const user = await manager.getUser()
      await manager.removeUser()
      await manager.signoutRedirect({id_token_hint: user?.id_token})
    })().catch(() => setSession({status: 'error'}))
  }
  return <SessionPortal session={session} signIn={signIn} signOut={signOut}/>
}
