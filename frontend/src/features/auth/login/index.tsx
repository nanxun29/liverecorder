import { useEffect, useState } from 'react'
import { useRouter } from '@tanstack/react-router'
import { toast } from 'sonner'
import { AlertCircle, AlertTriangle, ArrowRight, Loader2, Lock, User } from 'lucide-react'
import apiClient, { getApiErrorMessage, isBackendUnavailableError } from '@/api/client'
import { useAuthStore } from '@/stores/auth-store'
import { useBackendStatusStore } from '@/lib/backend-status'
import type { OAuthProviderInfo } from '@/types'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { PasswordInput } from '@/components/password-input'
import { AuthLayout } from '../auth-layout'

function sanitizeReturnUrl(value: string) {
  return value.startsWith('/') && !value.startsWith('//') ? value : ''
}

export function LoginPage({
  returnUrl = '',
  skipAutoRedirect = false,
}: {
  returnUrl?: string
  skipAutoRedirect?: boolean
}) {
  const router = useRouter()
  const [loading, setLoading] = useState(false)
  const [ssoLoading, setSsoLoading] = useState(false)
  const [providerLoaded, setProviderLoaded] = useState(false)
  const [provider, setProvider] = useState<OAuthProviderInfo | null>(null)
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const backendUnavailable = useBackendStatusStore((state) => state.unavailable)
  const backendMessage = useBackendStatusStore((state) => state.message)

  const ssoEnabled = Boolean(provider?.enabled)
  const localLoginEnabled = provider?.allowLocalPasswordLogin ?? true
  const safeReturnUrl = sanitizeReturnUrl(returnUrl)

  const buildSsoUrl = () => {
    const params = new URLSearchParams()
    if (safeReturnUrl) params.set('returnUrl', safeReturnUrl)
    if (rememberMe) params.set('rememberMe', 'true')
    const query = params.toString()
    return `/api/auth/oauth/start${query ? `?${query}` : ''}`
  }

  const startSso = () => {
    setSsoLoading(true)
    window.location.href = buildSsoUrl()
  }

  useEffect(() => {
    const controller = new AbortController()
    apiClient
      .get<OAuthProviderInfo>('/auth/oauth/provider', {
        timeout: 5000,
        signal: controller.signal
      })
      .then(({ data }) => {
        if (controller.signal.aborted) return
        setProvider(data)
        setProviderLoaded(true)
        if (data.enabled && data.autoRedirect && !skipAutoRedirect) {
          setSsoLoading(true)
          const params = new URLSearchParams()
          if (safeReturnUrl) params.set('returnUrl', safeReturnUrl)
          const query = params.toString()
          window.location.href = `/api/auth/oauth/start${query ? `?${query}` : ''}`
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setProvider(null)
          setProviderLoaded(true)
        }
      })
    return () => {
      controller.abort()
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const handleLogin = async (event: React.FormEvent) => {
    event.preventDefault()
    if (!username.trim() || !password) {
      toast.warning('请输入用户名和密码')
      return
    }
    setLoading(true)
    try {
      await useAuthStore.getState().login(username.trim(), password, rememberMe)
      toast.success('登录成功')
      if (safeReturnUrl) {
        router.history.replace(safeReturnUrl)
      } else {
        await router.navigate({ to: '/', replace: true })
      }
    } catch (error) {
      toast.error(
        isBackendUnavailableError(error)
          ? getApiErrorMessage(error)
          : getApiErrorMessage(error, '登录失败，请检查账号和密码')
      )
    } finally {
      setLoading(false)
    }
  }

  return (
    <AuthLayout>
      <div className='space-y-7'>
        <div className='space-y-1.5'>
          <h1 className='text-2xl font-bold tracking-tight'>欢迎回来</h1>
          <p className='text-sm text-muted-foreground'>登录后继续管理直播间与录制任务。</p>
        </div>

        {backendUnavailable && (
          <Alert variant='destructive'>
            <AlertCircle />
            <AlertTitle>后端服务暂时不可用</AlertTitle>
            <AlertDescription>{backendMessage}</AlertDescription>
          </Alert>
        )}

        {provider?.misconfigured && (
          <Alert variant='warning'>
            <AlertTriangle />
            <AlertTitle>单点登录配置不完整</AlertTitle>
            <AlertDescription>
              {provider.misconfiguredReason ?? '请联系管理员检查单点登录设置。'}
            </AlertDescription>
          </Alert>
        )}

        {!providerLoaded ? (
          <div className='space-y-4'>
            <Skeleton className='h-10 w-full' />
            <Skeleton className='h-10 w-full' />
            <Skeleton className='h-10 w-full' />
          </div>
        ) : !ssoEnabled && !localLoginEnabled ? (
          <Alert variant='destructive'>
            <AlertCircle />
            <AlertTitle>暂无可用的登录方式</AlertTitle>
            <AlertDescription>
              当前已禁用本地密码登录，且未正确启用单点登录，请通过服务端配置恢复访问。
            </AlertDescription>
          </Alert>
        ) : (
          <>
            {ssoEnabled && (
              <div className='space-y-4'>
                <Button
                  type='button'
                  variant='outline'
                  className='h-10 w-full'
                  disabled={ssoLoading}
                  onClick={startSso}
                >
                  {ssoLoading && <Loader2 className='animate-spin' />}
                  使用 {provider?.displayName || '单点登录'} 登录
                </Button>
                {localLoginEnabled && (
                  <div className='relative'>
                    <div className='absolute inset-0 flex items-center'>
                      <span className='w-full border-t' />
                    </div>
                    <div className='relative flex justify-center text-xs'>
                      <span className='bg-background px-2 text-muted-foreground'>或使用本地账号</span>
                    </div>
                  </div>
                )}
              </div>
            )}

            {localLoginEnabled && (
              <form className='space-y-4' autoComplete='on' onSubmit={handleLogin}>
                <div className='space-y-2'>
                  <Label htmlFor='username' className='text-[13px]'>
                    用户名
                  </Label>
                  <div className='relative'>
                    <User className='pointer-events-none absolute top-1/2 inset-s-3 size-4 -translate-y-1/2 text-muted-foreground' />
                    <Input
                      id='username'
                      name='username'
                      className='h-10 ps-9'
                      placeholder='请输入用户名'
                      autoComplete='username'
                      spellCheck={false}
                      value={username}
                      onChange={(event) => setUsername(event.target.value)}
                    />
                  </div>
                </div>

                <div className='space-y-2'>
                  <Label htmlFor='password' className='text-[13px]'>
                    密码
                  </Label>
                  <div className='relative'>
                    <Lock className='pointer-events-none absolute top-1/2 inset-s-3 z-10 size-4 -translate-y-1/2 text-muted-foreground' />
                    <PasswordInput
                      id='password'
                      name='password'
                      className='h-10 ps-9'
                      placeholder='请输入密码'
                      autoComplete='current-password'
                      value={password}
                      onChange={(event) => setPassword(event.target.value)}
                    />
                  </div>
                </div>

                <label className='flex items-center gap-2 text-[13px] text-muted-foreground'>
                  <Checkbox
                    checked={rememberMe}
                    onCheckedChange={(checked) => setRememberMe(checked === true)}
                  />
                  记住登录状态（30 天）
                </label>

                <Button type='submit' className='h-10 w-full' disabled={loading}>
                  {loading && <Loader2 className='animate-spin' />}
                  登录控制台
                  <ArrowRight />
                </Button>
              </form>
            )}
          </>
        )}
      </div>
    </AuthLayout>
  )
}
