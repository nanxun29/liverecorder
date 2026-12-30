import { AlertTriangle, Trash2 } from 'lucide-react'
import {
  cleanupOperationKindLabels,
  isCleanupTerminalStatus,
  isTerminalStatus,
} from '@/api/operations'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { useBackendStatusStore } from '@/lib/backend-status'
import { useOperationsStore } from '@/stores/operations-store'
import { OperationProgressCard } from '@/components/operation/operation-progress-card'
import { cn } from '@/lib/utils'

export function GlobalStatusBanners() {
  const unavailable = useBackendStatusStore((state) => state.unavailable)
  const message = useBackendStatusStore((state) => state.message)
  const jobs = useOperationsStore((state) => state.jobs)
  const cleanupOperations = useOperationsStore((state) => state.cleanupOperations)
  const cancelCleanup = useOperationsStore((state) => state.cancelCleanup)

  const activeJobs = Object.values(jobs).filter((job) => !isTerminalStatus(job.status))
  const activeCleanups = Object.values(cleanupOperations).filter(
    (op) => !isCleanupTerminalStatus(op.status)
  )

  if (!unavailable && activeJobs.length === 0 && activeCleanups.length === 0) {
    return null
  }

  return (
    <div className='mx-auto w-full max-w-[1440px] space-y-2 px-4 pt-4 sm:px-6 lg:px-8'>
      {unavailable && (
        <Alert variant='destructive'>
          <AlertTriangle />
          <AlertTitle>后端服务暂时不可用</AlertTitle>
          <AlertDescription>{message}</AlertDescription>
        </Alert>
      )}
      {(activeJobs.length > 0 || activeCleanups.length > 0) && (
        <div className='space-y-2' aria-label='后台任务进度'>
          {activeJobs.map((job) => (
            <OperationProgressCard key={job.id} job={job} />
          ))}
          {activeCleanups.map((op) => {
            const isCancelling = Boolean(op.cancelRequestedAt)
            const hasTotal = op.totalSessionCount > 0
            const percent = hasTotal
              ? Math.max(0, Math.min(100, Math.round((op.processedSessionCount / op.totalSessionCount) * 100)))
              : 0
            return (
              <Card key={op.id} className='gap-0 py-3'>
                <CardContent className='space-y-2 px-4'>
                  <div className='flex flex-wrap items-center justify-between gap-2'>
                    <div className='flex min-w-0 items-center gap-2'>
                      <Trash2 className='size-4 shrink-0 text-sky-600 dark:text-sky-400' />
                      <span className='truncate text-sm font-semibold'>
                        {cleanupOperationKindLabels[op.kind] ?? '后台清理'}
                      </span>
                      <Badge variant='secondary' className='shrink-0'>
                        {isCancelling ? '正在取消…' : op.status === 'queued' ? '排队中' : '进行中'}
                      </Badge>
                    </div>
                    <Button
                      size='sm'
                      variant='outline'
                      className='text-destructive hover:text-destructive'
                      disabled={op.canCancel === false || isCancelling}
                      onClick={() => void cancelCleanup(op.id)}
                    >
                      {isCancelling ? '取消中…' : '取消'}
                    </Button>
                  </div>
                  <div className='h-2 w-full overflow-hidden rounded-full bg-muted'>
                    <div
                      className={cn(
                        'h-full rounded-full transition-all',
                        isCancelling ? 'bg-amber-500' : 'bg-primary',
                        !hasTotal && 'animate-pulse'
                      )}
                      style={{ width: hasTotal ? `${percent}%` : '45%' }}
                    />
                  </div>
                  <div className='flex flex-wrap gap-x-3 gap-y-1 text-xs text-muted-foreground'>
                    {hasTotal && (
                      <span>
                        已处理 {op.processedSessionCount}/{op.totalSessionCount} 个会话
                      </span>
                    )}
                    <span>已删会话 {op.deletedSessionCount}</span>
                    {op.deleteFiles && <span>已删文件 {op.deletedFileCount}</span>}
                  </div>
                </CardContent>
              </Card>
            )
          })}
        </div>
      )}
    </div>
  )
}
