import { AlertTriangle, Ban, CheckCircle2, Info, XCircle } from 'lucide-react'
import {
  getOperationJobTitle,
  isTerminalStatus,
  operationJobStatusLabels,
  type OperationJob,
} from '@/api/operations'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { useOperationsStore } from '@/stores/operations-store'
import useDialogState from '@/hooks/use-dialog-state'
import { cn } from '@/lib/utils'

export function OperationProgressCard({
  job,
  title,
  dismissible = false
}: {
  job: OperationJob
  title?: string
  dismissible?: boolean
}) {
  const [confirmOpen, setConfirmOpen] = useDialogState()
  const cancel = useOperationsStore((state) => state.cancel)
  const dismiss = useOperationsStore((state) => state.dismiss)

  const isActive = !isTerminalStatus(job.status)
  const isCancelling = isActive && Boolean(job.cancelRequestedAt)
  const statusLabel = operationJobStatusLabels[job.status] ?? job.status
  const hasDeterminateProgress =
    (job.progressPercent !== null && job.progressPercent !== undefined) || job.progressTotal > 0

  const percentage =
    job.progressPercent !== null && job.progressPercent !== undefined
      ? Math.max(0, Math.min(100, Math.round(job.progressPercent)))
      : job.progressTotal > 0
        ? Math.max(0, Math.min(100, Math.round((job.progressCurrent / job.progressTotal) * 100)))
        : 0

  const progressText =
    job.progressTotal > 0
      ? `${job.progressCurrent}/${job.progressTotal}${job.progressUnit ?? ''}`
      : job.progressCurrent > 0
        ? `${Math.round(job.progressCurrent)}${job.progressUnit ?? ''}`
        : ''

  const StatusIcon =
    job.status === 'succeeded'
      ? CheckCircle2
      : job.status === 'failed'
        ? XCircle
        : job.status === 'cancelled'
          ? Ban
          : Info

  return (
    <Card
      className={cn(
        'gap-0 py-3',
        job.status === 'failed' && 'border-destructive/40',
        job.status === 'succeeded' && 'border-emerald-500/40'
      )}
    >
      <CardContent className='space-y-2 px-4'>
        <div className='flex flex-wrap items-center justify-between gap-2'>
          <div className='flex min-w-0 items-center gap-2'>
            <StatusIcon
              className={cn(
                'size-4 shrink-0',
                job.status === 'succeeded' && 'text-emerald-600 dark:text-emerald-400',
                job.status === 'failed' && 'text-destructive',
                isActive && 'text-sky-600 dark:text-sky-400'
              )}
            />
            <span className='truncate text-sm font-semibold'>
              {title ?? getOperationJobTitle(job)}
            </span>
            <Badge variant='secondary' className='shrink-0'>
              {isCancelling ? '正在取消…' : statusLabel}
            </Badge>
          </div>
          <div className='flex shrink-0 items-center gap-2'>
            {isActive && (
              <Button
                size='sm'
                variant='outline'
                className='text-destructive hover:text-destructive'
                disabled={!job.canCancel || isCancelling}
                onClick={() => setConfirmOpen(true)}
              >
                {isCancelling ? '取消中…' : '取消'}
              </Button>
            )}
            {dismissible && !isActive && (
              <Button size='sm' variant='ghost' onClick={() => dismiss(job.id)}>
                收起
              </Button>
            )}
          </div>
        </div>

        {isActive && (
          <div className='h-2 w-full overflow-hidden rounded-full bg-muted'>
            <div
              className={cn(
                'h-full rounded-full transition-all',
                isCancelling ? 'bg-amber-500' : 'bg-primary',
                !hasDeterminateProgress && 'animate-pulse'
              )}
              style={{ width: hasDeterminateProgress ? `${percentage}%` : '45%' }}
            />
          </div>
        )}

        <div className='flex flex-wrap gap-x-3 gap-y-1 text-xs text-muted-foreground'>
          {job.stage && <span>{job.stage}</span>}
          {job.message && <span>{job.message}</span>}
          {hasDeterminateProgress && progressText && <span>{progressText}</span>}
        </div>

        {job.errorMessage && (
          <div className='flex items-start gap-2 rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-xs text-destructive'>
            <AlertTriangle className='mt-0.5 size-3.5 shrink-0' />
            <span>{job.errorMessage}</span>
          </div>
        )}

        {job.warnings?.length > 0 && (
          <ul className='list-disc space-y-0.5 pl-5 text-xs text-muted-foreground'>
            {job.warnings.slice(0, 5).map((warning, index) => (
              <li key={index}>{warning}</li>
            ))}
          </ul>
        )}
      </CardContent>

      <ConfirmDialog
        open={!!confirmOpen}
        onOpenChange={setConfirmOpen}
        title='确认取消该后台任务？'
        desc='取消后正在执行的工作会尽快停止（转码/修复会同时结束 ffmpeg 进程）。'
        confirmText='取消任务'
        cancelBtnText='继续执行'
        destructive
        handleConfirm={() => {
          setConfirmOpen(null)
          void cancel(job.id)
        }}
        className='sm:max-w-md'
      />
    </Card>
  )
}
