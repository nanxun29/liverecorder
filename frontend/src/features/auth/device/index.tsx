import { useState } from 'react'
import { Loader2 } from 'lucide-react'
import { buildApiUrl } from '@/api/client'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { AuthLayout } from '../auth-layout'

export function AuthDevicePage({ userCode = '' }: { userCode?: string }) {
  const [code, setCode] = useState(userCode.trim())
  const [redirecting, setRedirecting] = useState(false)

  const trimmedCode = code.trim()
  const hasCode = trimmedCode.length > 0

  const continueToProvider = (event: React.FormEvent) => {
    event.preventDefault()
    if (!hasCode) return
    setRedirecting(true)
    window.location.href = buildApiUrl('/auth/oauth/start', {
      flow: 'device',
      userCode: trimmedCode,
    })
  }

  return (
    <AuthLayout>
      <form className='space-y-6' onSubmit={continueToProvider}>
        <div className='space-y-1.5'>
          <h1 className='text-2xl font-bold tracking-tight'>在浏览器中完成授权</h1>
          <p className='text-sm text-muted-foreground'>
            {userCode
              ? '请确认客户端中显示的设备码与此处一致，然后继续登录。'
              : '请输入客户端中显示的设备码，然后继续前往单点登录。'}
          </p>
        </div>

        {userCode ? (
          <div className='rounded-xl border border-dashed bg-muted/40 px-4 py-7 text-center font-mono text-3xl font-semibold tracking-[0.3em]'>
            {trimmedCode}
          </div>
        ) : (
          <div className='space-y-2'>
            <Label htmlFor='device-user-code'>设备码</Label>
            <Input
              id='device-user-code'
              className='h-11 text-center font-mono text-lg tracking-[0.2em] uppercase'
              placeholder='例如：ABCD-1234'
              value={code}
              onChange={(event) => setCode(event.target.value)}
            />
          </div>
        )}

        <Button type='submit' className='h-10 w-full' disabled={!hasCode || redirecting}>
          {redirecting && <Loader2 className='animate-spin' />}
          继续前往身份提供方登录
        </Button>
      </form>
    </AuthLayout>
  )
}
