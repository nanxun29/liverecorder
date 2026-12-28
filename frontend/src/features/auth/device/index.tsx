import { useState } from 'react'
import { Loader2 } from 'lucide-react'
import { buildApiUrl } from '@/api/client'
import { Button } from '@/components/ui/button'
import { AuthLayout } from '../auth-layout'

export function AuthDevicePage({ userCode = '' }: { userCode?: string }) {
  const [redirecting, setRedirecting] = useState(false)

  const startUrl = buildApiUrl('/auth/oauth/start', {
    flow: 'device',
    userCode
  })

  const continueToProvider = () => {
    setRedirecting(true)
    window.location.href = startUrl
  }

  return (
    <AuthLayout>
      <div className='space-y-6'>
        <div className='space-y-1.5'>
          <h1 className='text-2xl font-bold tracking-tight'>在浏览器中完成授权</h1>
          <p className='text-sm text-muted-foreground'>
            请确认 App 中显示的设备码与此处一致，然后继续登录。
          </p>
        </div>
        <div className='rounded-xl border border-dashed bg-muted/40 px-4 py-7 text-center font-mono text-3xl font-semibold tracking-[0.3em]'>
          {userCode || '----'}
        </div>
        <Button className='h-10 w-full' disabled={redirecting} onClick={continueToProvider}>
          {redirecting && <Loader2 className='animate-spin' />}
          继续前往身份提供方登录
        </Button>
      </div>
    </AuthLayout>
  )
}
