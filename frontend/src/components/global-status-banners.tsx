import { AlertTriangle } from 'lucide-react'
import { isTerminalStatus } from '@/api/operations'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { useBackendStatusStore } from '@/lib/backend-status'
import { useOperationsStore } from '@/stores/operations-store'
import { OperationProgressCard } from '@/components/operation/operation-progress-card'

export function GlobalStatusBanners() {
  const unavailable = useBackendStatusStore((state) => state.unavailable)
  const message = useBackendStatusStore((state) => state.message)
  const jobs = useOperationsStore((state) => state.jobs)
  const activeJobs = Object.values(jobs).filter((job) => !isTerminalStatus(job.status))

  if (!unavailable && activeJobs.length === 0) {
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
      {activeJobs.length > 0 && (
        <div className='space-y-2' aria-label='后台任务进度'>
          {activeJobs.map((job) => (
            <OperationProgressCard key={job.id} job={job} />
          ))}
        </div>
      )}
    </div>
  )
}
