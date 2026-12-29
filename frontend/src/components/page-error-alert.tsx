import type { ReactNode } from 'react'
import { AlertCircle, AlertTriangle, Info, RefreshCw } from 'lucide-react'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'

/** Unified compact load-error alert with an optional inline Retry button. */
export function LoadErrorAlert({
  title = '加载失败',
  message,
  onRetry,
  retrying = false,
  className,
}: {
  title?: string
  message: string
  onRetry?: () => void
  retrying?: boolean
  className?: string
}) {
  return (
    <Alert variant='destructive' className={className}>
      <AlertCircle />
      <div className='col-start-2 flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between'>
        <div className='min-w-0 space-y-0.5'>
          <AlertTitle className='col-start-auto'>{title}</AlertTitle>
          <AlertDescription className='col-start-auto'>{message}</AlertDescription>
        </div>
        {onRetry && (
          <Button
            type='button'
            size='sm'
            variant='outline'
            disabled={retrying}
            onClick={onRetry}
            className='w-fit shrink-0'
          >
            <RefreshCw className={cn('size-3.5', retrying && 'animate-spin')} />
            重试
          </Button>
        )}
      </div>
    </Alert>
  )
}

/**
 * Compact header status pill (Decision 6C): zero extra banner row.
 * Desktop supports hover tooltip + click popover; mobile touch screens open the full detail popover on tap.
 */
export function HeaderStatusPill({
  label,
  title,
  description,
  tone = 'warning',
  extra,
}: {
  label: string
  title: string
  description: ReactNode
  tone?: 'warning' | 'destructive' | 'info'
  extra?: ReactNode
}) {
  const toneStyles = {
    warning: {
      pill: 'border-amber-500/40 bg-amber-500/10 text-amber-700 hover:bg-amber-500/15 dark:text-amber-300',
      dot: 'bg-amber-500',
      icon: AlertTriangle,
      iconClass: 'text-amber-600 dark:text-amber-400',
    },
    destructive: {
      pill: 'border-destructive/40 bg-destructive/10 text-destructive hover:bg-destructive/15',
      dot: 'bg-destructive',
      icon: AlertCircle,
      iconClass: 'text-destructive',
    },
    info: {
      pill: 'border-sky-500/40 bg-sky-500/10 text-sky-700 hover:bg-sky-500/15 dark:text-sky-300',
      dot: 'bg-sky-500',
      icon: Info,
      iconClass: 'text-sky-600 dark:text-sky-400',
    },
  }[tone]

  const Icon = toneStyles.icon

  return (
    <DropdownMenu>
      <Tooltip>
        <TooltipTrigger asChild>
          <DropdownMenuTrigger asChild>
            <button
              type='button'
              className={cn(
                'inline-flex max-w-full items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-xs font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
                toneStyles.pill
              )}
            >
              <span className={cn('size-1.5 shrink-0 rounded-full', toneStyles.dot)} />
              <span className='truncate'>{label}</span>
            </button>
          </DropdownMenuTrigger>
        </TooltipTrigger>
        <TooltipContent side='bottom' className='max-w-xs'>
          点击查看详情：{title}
        </TooltipContent>
      </Tooltip>
      <DropdownMenuContent
        align='start'
        className='w-[min(22rem,calc(100vw-2rem))] space-y-2 p-3.5 text-xs'
      >
        <div className='flex items-start gap-2'>
          <Icon className={cn('mt-0.5 size-4 shrink-0', toneStyles.iconClass)} />
          <div className='min-w-0 space-y-1'>
            <div className='font-semibold text-foreground'>{title}</div>
            <div className='leading-relaxed break-words text-muted-foreground'>{description}</div>
          </div>
        </div>
        {extra && <div className='border-t pt-2'>{extra}</div>}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** Wraps an element (including disabled buttons via span) with a Shadcn Tooltip when label is provided. */
export function HintTooltip({
  content,
  children,
  side,
}: {
  content?: ReactNode
  children: ReactNode
  side?: 'top' | 'bottom' | 'left' | 'right'
}) {
  if (!content) {
    return <>{children}</>
  }

  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <span className='inline-flex'>{children}</span>
      </TooltipTrigger>
      <TooltipContent side={side}>{content}</TooltipContent>
    </Tooltip>
  )
}
