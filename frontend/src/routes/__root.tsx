import { useState } from 'react'
import { AlertTriangle, Compass } from 'lucide-react'
import { type QueryClient } from '@tanstack/react-query'
import {
  createRootRouteWithContext,
  Link,
  Outlet,
  type ErrorComponentProps,
} from '@tanstack/react-router'
import { Toaster } from '@/components/ui/sonner'
import { Button } from '@/components/ui/button'

function NotFound() {
  return (
    <div className='flex h-svh flex-col items-center justify-center gap-5 px-6 text-center'>
      <div className='flex size-12 items-center justify-center rounded-xl border bg-muted/50 text-muted-foreground'>
        <Compass className='size-6' />
      </div>
      <div className='space-y-1.5'>
        <p className='text-xs font-medium tracking-[0.2em] text-muted-foreground'>404</p>
        <h1 className='text-2xl font-bold tracking-tight'>页面不存在</h1>
        <p className='max-w-sm text-sm text-muted-foreground'>
          你访问的页面可能已被移除、重命名，或暂时不可用。
        </p>
      </div>
      <Button asChild>
        <Link to='/'>返回运行中心</Link>
      </Button>
    </div>
  )
}

function RootError({ error }: ErrorComponentProps) {
  const [reloadKey] = useState(0)
  const message =
    error instanceof Error && error.message
      ? error.message
      : '加载页面时发生未知错误，请刷新后重试。'
  return (
    <div className='flex h-svh flex-col items-center justify-center gap-5 px-6 text-center'>
      <div className='flex size-12 items-center justify-center rounded-xl border border-destructive/30 bg-destructive/10 text-destructive'>
        <AlertTriangle className='size-6' />
      </div>
      <div className='space-y-1.5'>
        <h1 className='text-2xl font-bold tracking-tight'>页面出现异常</h1>
        <p className='max-w-md text-sm break-words text-muted-foreground'>{message}</p>
      </div>
      <Button key={reloadKey} onClick={() => window.location.reload()}>
        刷新页面
      </Button>
    </div>
  )
}

export const Route = createRootRouteWithContext<{
  queryClient: QueryClient
}>()({
  component: () => (
    <>
      <Outlet />
      <Toaster duration={4000} richColors closeButton position='top-right' />
    </>
  ),
  notFoundComponent: NotFound,
  errorComponent: RootError,
})
