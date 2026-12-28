import { cn } from '@/lib/utils'

export function PlatformMark({
  name,
  showLabel = true,
  className
}: {
  name?: string | null
  showLabel?: boolean
  className?: string
}) {
  const label = name?.trim() || '未知平台'
  const value = label.toLowerCase()
  const kind =
    value.includes('哔哩') || value.includes('bili')
      ? 'bilibili'
      : value.includes('抖音') || value.includes('douyin') || value.includes('tiktok')
        ? 'douyin'
        : value.includes('斗鱼') || value.includes('douyu')
          ? 'douyu'
          : 'generic'

  return (
    <span
      className={cn('inline-flex items-center gap-1 text-xs text-muted-foreground', className)}
      title={label}
    >
      <svg
        viewBox='0 0 24 24'
        className='size-4 shrink-0'
        fill='none'
        stroke='currentColor'
        strokeWidth='1.7'
        strokeLinecap='round'
        strokeLinejoin='round'
        aria-hidden='true'
      >
        {kind === 'bilibili' && (
          <>
            <path d='m8 3 3 3M16 3l-3 3' />
            <rect x='3' y='6' width='18' height='14' rx='4' />
            <path d='M8.5 11.5v2.5M15.5 11.5v2.5M9 17c1.8 1.1 4.2 1.1 6 0' />
          </>
        )}
        {kind === 'douyin' && (
          <path d='M14 4v10.2a4 4 0 1 1-3-3.86V7.1c2.25 1.9 4.35 2.9 7 2.9V7.1c-1.8-.1-3.15-1.05-4-3.1Z' />
        )}
        {kind === 'douyu' && (
          <>
            <path d='M3 12c3.8-5.4 9.5-6.9 16-4.1l2-2v7.8l-2-1.6C14.1 17.6 7.8 17.8 3 12Z' />
            <circle cx='15.8' cy='9.5' r='1' />
          </>
        )}
        {kind === 'generic' && (
          <>
            <circle cx='12' cy='12' r='8.5' />
            <path d='M3.5 12h17M12 3.5c2.4 2.4 3.6 5.2 3.6 8.5S14.4 18.1 12 20.5C9.6 18.1 8.4 15.3 8.4 12S9.6 5.9 12 3.5Z' />
          </>
        )}
      </svg>
      {showLabel ? <span className='truncate'>{label}</span> : <span className='sr-only'>{label}</span>}
    </span>
  )
}
