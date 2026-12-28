import { Inbox } from 'lucide-react'
import { type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

export function EmptyState({
  title = '暂无数据',
  description,
  actionText,
  onAction,
  icon,
  className
}: {
  title?: string
  description?: string
  actionText?: string
  onAction?: () => void
  icon?: ReactNode
  className?: string
}) {
  return (
    <div
      className={cn(
        'flex flex-col items-center justify-center gap-2 rounded-lg border border-dashed px-6 py-10 text-center',
        className
      )}
    >
      <div className='mb-1 flex size-10 items-center justify-center rounded-full bg-muted text-muted-foreground'>
        {icon ?? <Inbox className='size-5' />}
      </div>
      <div className='text-sm font-medium'>{title}</div>
      {description && <div className='max-w-md text-xs text-muted-foreground'>{description}</div>}
      {actionText && onAction && (
        <Button size='sm' variant='outline' className='mt-2' onClick={onAction}>
          {actionText}
        </Button>
      )}
    </div>
  )
}
