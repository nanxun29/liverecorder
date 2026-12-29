import { useEffect, useRef, useState } from 'react'
import { useRouter } from '@tanstack/react-router'
import { toast } from 'sonner'
import { AlertCircle, Loader2 } from 'lucide-react'
import { getApiErrorMessage } from '@/api/client'
import { useAuthStore } from '@/stores/auth-store'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { AuthLayout } from '../auth-layout'

function readHashParams(): Record<string, string> {
  const raw = window.location.hash.startsWith('#') ? window.location.hash.slice(1) : window.location.hash
  const params: Record<string, string> = {}
  try {
    const search = new URLSearchParams(raw)
    search.forEach((value, key) => {
      params[key] = value
    })
  } catch {
    // Ignore malformed hash fragments.
  }
  return params
}

function sanitizeReturnUrl(value?: string) {
  return value && value.startsWith('/') && !value.startsWith('//') ? value : ''
}

export function AuthCallbackPage({ fallbackReturnUrl = '' }: { fallbackReturnUrl?: string }) {
  const router = useRouter()
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState('')
  // Keep the fragment params stable across StrictMode effect re-runs.
  const paramsRef = useRef<Record<string, string> | null>(null)
  if (!paramsRef.current) {
    paramsRef.current = readHashParams()
  }

  useEffect(() => {
    let cancelled = false
    const params = paramsRef.current ?? {}
    // Never keep the token in the visible url / history.
    window.history.replaceState(null, '', window.location.pathname)

    const run = async () => {
      if (params.error) {
        setErrorMessage(params.error)
        setLoading(false)
        return
      }

      if (!params.token) {
        setErrorMessage('登录回调缺少令牌，请重新登录。')
        setLoading(false)
        return
      }

      try {
        await useAuthStore
          .getState()
          .completeOAuthLogin(
            params.token,
            params.expiresAt ?? new Date(Date.now() + 12 * 3600 * 1000).toISOString(),
            params.rememberMe === '1'
          )
        if (cancelled) return
        toast.success('单点登录成功')
        const returnUrl = sanitizeReturnUrl(params.returnUrl) || sanitizeReturnUrl(fallbackReturnUrl)
        if (returnUrl) {
          router.history.replace(returnUrl)
        } else {
          await router.navigate({ to: '/', replace: true })
        }
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(getApiErrorMessage(error, '单点登录失败，请重新登录。'))
        }
      } finally {
        if (!cancelled) setLoading(false)
      }
    }

    void run()
    return () => {
      cancelled = true
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  return (
    <AuthLayout>
      <div className='space-y-6'>
        {loading ? (
          <>
            <div className='space-y-1.5'>
              <h1 className='text-2xl font-bold tracking-tight'>正在完成单点登录…</h1>
              <p className='text-sm text-muted-foreground'>请稍候，正在校验身份并创建会话。</p>
            </div>
            <div className='flex items-center gap-3 rounded-lg border bg-muted/40 px-4 py-3 text-sm text-muted-foreground'>
              <Loader2 className='size-4 animate-spin text-primary' />
              <span>正在验证登录状态</span>
            </div>
          </>
        ) : (
          <>
            <div className='space-y-1.5'>
              <h1 className='text-2xl font-bold tracking-tight'>单点登录失败</h1>
              <p className='text-sm text-muted-foreground'>未能完成身份校验，请重新登录。</p>
            </div>
            {errorMessage && (
              <Alert variant='destructive'>
                <AlertCircle />
                <AlertDescription>{errorMessage}</AlertDescription>
              </Alert>
            )}
            <Button
              className='h-10 w-full'
              onClick={() =>
                void router.navigate({
                  to: '/login',
                  search: { ssoError: '1' },
                  replace: true,
                })
              }
            >
              返回登录页
            </Button>
          </>
        )}
      </div>
    </AuthLayout>
  )
}
