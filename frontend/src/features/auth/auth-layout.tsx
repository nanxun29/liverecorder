import { CloudUpload, Radio, Video } from 'lucide-react'
import { Logo } from '@/assets/logo'
import { ThemeSwitch } from '@/components/theme-switch'

type AuthLayoutProps = {
  children: React.ReactNode
}

const highlights = [
  { icon: Radio, title: '自动巡检与开录', text: '直播一开始就自动进入录制流程' },
  { icon: Video, title: '分片录制与弹幕留存', text: '断流自动重连，弹幕同步落盘' },
  { icon: CloudUpload, title: '转码上传一体化', text: '后台队列处理、失败恢复与日报回顾' }
]

export function AuthLayout({ children }: AuthLayoutProps) {
  return (
    <div className='grid min-h-svh bg-background lg:grid-cols-[1.1fr_1fr]'>
      <aside className='relative hidden overflow-hidden bg-zinc-950 text-zinc-50 lg:flex lg:flex-col lg:justify-between lg:p-12'>
        <div
          aria-hidden='true'
          className='pointer-events-none absolute inset-0 bg-[radial-gradient(ellipse_at_top_left,rgba(255,255,255,0.12),transparent_55%),radial-gradient(ellipse_at_bottom_right,rgba(52,211,153,0.16),transparent_50%)]'
        />
        <div
          aria-hidden='true'
          className='pointer-events-none absolute inset-0 opacity-[0.07] [background-image:linear-gradient(to_right,white_1px,transparent_1px),linear-gradient(to_bottom,white_1px,transparent_1px)] [background-size:48px_48px]'
        />

        <div className='relative flex items-center gap-3'>
          <span className='flex size-10 items-center justify-center rounded-xl bg-white text-zinc-950'>
            <Logo className='size-5' />
          </span>
          <h2 className='text-lg font-semibold tracking-tight'>Live Recorder</h2>
        </div>

        <div className='relative max-w-md space-y-8'>
          <div className='space-y-3'>
            <h2 className='text-4xl leading-tight font-semibold tracking-tight'>
              让每一场直播
              <br />
              都完整留存
            </h2>
            <p className='text-sm leading-relaxed text-zinc-400'>
              自托管的直播监控录制平台，从开播检测到转码上传全程自动完成。
            </p>
          </div>
          <ul className='space-y-4'>
            {highlights.map((item) => (
              <li key={item.title} className='flex items-start gap-3'>
                <span className='mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-lg border border-white/10 bg-white/5'>
                  <item.icon className='size-4 text-emerald-300' />
                </span>
                <span>
                  <span className='block text-sm font-medium'>{item.title}</span>
                  <span className='block text-xs text-zinc-400'>{item.text}</span>
                </span>
              </li>
            ))}
          </ul>
        </div>

        <div className='relative flex items-center gap-2 text-xs text-zinc-500'>
          <span className='relative flex size-2'>
            <span className='absolute inline-flex size-full animate-ping rounded-full bg-emerald-400 opacity-60' />
            <span className='relative inline-flex size-2 rounded-full bg-emerald-400' />
          </span>
          本地部署 · 数据完全自持
        </div>
      </aside>

      <div className='flex min-h-svh flex-col bg-background'>
        <div className='flex items-center justify-between px-5 pt-5 sm:px-8 sm:pt-6'>
          <div className='flex items-center gap-2.5 lg:invisible'>
            <span className='flex size-8 items-center justify-center rounded-lg bg-primary text-primary-foreground'>
              <Logo className='size-4' />
            </span>
            <h2 className='text-sm font-semibold tracking-tight'>Live Recorder</h2>
          </div>
          <ThemeSwitch />
        </div>
        <div className='flex flex-1 items-center justify-center px-5 py-10 sm:px-8'>
          <div className='w-full max-w-sm'>{children}</div>
        </div>
      </div>
    </div>
  )
}
