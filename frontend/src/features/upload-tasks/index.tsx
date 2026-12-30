import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  CircleCheck,
  CircleX,
  CloudUpload,
  Loader2,
  MoreHorizontal,
  RefreshCw,
  RotateCcw,
  Upload,
  X
} from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useIsDesktop } from '@/hooks/use-mobile'
import { Main } from '@/components/layout/main'
import { PageHeader, StatsStrip, StatsStripItem } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { HeaderStatusPill, LoadErrorAlert } from '@/components/page-error-alert'
import { PlatformMark } from '@/components/platform-mark'
import { SearchInput } from '@/components/search-input'
import { StatusBadge } from '@/components/status-badge'
import { PaginationBar } from '@/components/pagination-bar'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger
} from '@/components/ui/dropdown-menu'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import type {
  UploadQueueHealth,
  UploadTaskItem,
  UploadTaskListResponse
} from '@/types'
import { platformLabelMap, uploadStatusLabelMap } from '@/types'
import { formatDate, formatFileSize } from '@/lib/format'

const FILTER_OPTIONS = [
  { label: '全部', value: 'all' },
  { label: '待上传', value: '0' },
  { label: '已上传', value: '1' },
  { label: '上传失败', value: '2' },
  { label: '上传中', value: '3' },
  { label: '排队中', value: '4' },
  { label: '等待重试', value: '5' }
]

function formatProgress(value?: number) {
  return typeof value === 'number' && Number.isFinite(value)
    ? `${Math.max(0, Math.min(100, value)).toFixed(1)}%`
    : '--'
}

function canUpload(task: UploadTaskItem) {
  return ![1, 3, 4].includes(task.uploadStatus)
}

function isUploadInProgress(task: UploadTaskItem) {
  return [3, 4, 5].includes(task.uploadStatus)
}

function mergeItems(previousItems: UploadTaskItem[], nextItems: UploadTaskItem[]) {
  const previousById = new Map(previousItems.map((item) => [item.recordTaskId, item]))
  return nextItems.map((item) => {
    const previous = previousById.get(item.recordTaskId)
    return previous && JSON.stringify(previous) === JSON.stringify(item) ? previous : item
  })
}

export function UploadTasksPage() {
  const navigate = useNavigate()
  const isWideDesktop = useIsDesktop()
  const { submitJob } = useJobSubmission()

  const [initialLoading, setInitialLoading] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [items, setItems] = useState<UploadTaskItem[]>([])
  const [totalCount, setTotalCount] = useState(0)
  const [notUploadedCount, setNotUploadedCount] = useState(0)
  const [failedArtifactCount, setFailedArtifactCount] = useState(0)
  const [succeededCount, setSucceededCount] = useState(0)
  const [failedCount, setFailedCount] = useState(0)
  const [queuedCount, setQueuedCount] = useState(0)
  const [uploadingCount, setUploadingCount] = useState(0)
  const [waitingRetryCount, setWaitingRetryCount] = useState(0)
  const [matchingRetryableCount, setMatchingRetryableCount] = useState(0)
  const [queueHealth, setQueueHealth] = useState<UploadQueueHealth>({
    state: 'Healthy',
    isPaused: false
  })
  const [uploadStatusFilter, setUploadStatusFilter] = useState<string>('all')
  const [taskSearch, setTaskSearch] = useState('')
  const [currentPage, setCurrentPage] = useState(1)
  const [uploadingTaskIds, setUploadingTaskIds] = useState<Set<string>>(() => new Set())
  const [retryingFailed, setRetryingFailed] = useState(false)
  const [uploadingAllPending, setUploadingAllPending] = useState(false)
  const [resumingQueue, setResumingQueue] = useState(false)
  const [retryConfirmOpen, setRetryConfirmOpen] = useState(false)

  const pageSize = isWideDesktop ? 12 : 8
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize))
  const filteredItems = items

  const latest = useRef({
    currentPage,
    pageSize,
    uploadStatusFilter,
    taskSearch,
    counts: { queuedCount, uploadingCount, waitingRetryCount }
  })
  latest.current = {
    currentPage,
    pageSize,
    uploadStatusFilter,
    taskSearch,
    counts: { queuedCount, uploadingCount, waitingRetryCount }
  }

  const activeRequest = useRef<AbortController | null>(null)
  const resumeAbortRef = useRef<AbortController | null>(null)
  const resumeCancelledByUserRef = useRef(false)
  const requestSerial = useRef(0)
  const refreshTimer = useRef<number | null>(null)
  const searchTimer = useRef<number | null>(null)
  const loadRef = useRef<
    (options?: {
      background?: boolean
      cancelPrevious?: boolean
      preserveScroll?: boolean
    }) => Promise<void>
  >(async () => {})
  const scheduleRefreshRef = useRef<() => void>(() => {})

  const loadUploadStatus = useCallback(
    async (options: { background?: boolean; cancelPrevious?: boolean; preserveScroll?: boolean } = {}) => {
      if (
        activeRequest.current &&
        !activeRequest.current.signal.aborted &&
        !options.cancelPrevious
      ) {
        return
      }

      activeRequest.current?.abort()
      const controller = new AbortController()
      activeRequest.current = controller
      const serial = ++requestSerial.current
      const isInitial = items.length === 0 && !options.background
      setInitialLoading(isInitial)
      setRefreshing(!isInitial)
      if (!options.background) {
        setLoadError('')
      }
      const scrollTop = window.scrollY

      try {
        const { currentPage: page, pageSize: size, uploadStatusFilter: filter, taskSearch: keyword } =
          latest.current
        const params: Record<string, string | number> = {
          skip: (page - 1) * size,
          take: size
        }
        if (filter !== 'all') {
          params.uploadStatus = Number(filter)
        }
        if (keyword.trim()) {
          params.query = keyword.trim()
        }

        const { data } = await apiClient.get<UploadTaskListResponse>('/record-tasks/upload-status', {
          params,
          signal: controller.signal
        })
        if (serial !== requestSerial.current) {
          return
        }

        const maxPage = Math.max(1, Math.ceil(data.totalCount / size))
        if (page > maxPage) {
          setCurrentPage(maxPage)
          queueMicrotask(() => void loadRef.current({ cancelPrevious: true, preserveScroll: true }))
          return
        }

        setItems((prev) => mergeItems(prev, data.items))
        setTotalCount(data.totalCount)
        setNotUploadedCount(data.notUploadedCount)
        setFailedArtifactCount(data.failedArtifactCount)
        setSucceededCount(data.succeededCount)
        setFailedCount(data.failedCount)
        setQueuedCount(data.queuedCount)
        setUploadingCount(data.uploadingCount)
        setWaitingRetryCount(data.waitingRetryCount)
        setMatchingRetryableCount(data.matchingRetryableCount ?? 0)
        setQueueHealth(data.queueHealth ?? { state: 'Healthy', isPaused: false })
        // Keep the polling scheduler in sync even before React flushes these updates.
        latest.current.counts = {
          queuedCount: data.queuedCount,
          uploadingCount: data.uploadingCount,
          waitingRetryCount: data.waitingRetryCount
        }
        if (options.preserveScroll !== false) {
          requestAnimationFrame(() => window.scrollTo({ top: scrollTop }))
        }
      } catch (error) {
        if (controller.signal.aborted) {
          return
        }
        setLoadError(getApiErrorMessage(error, '上传任务列表加载失败，请稍后重试。'))
      } finally {
        if (serial === requestSerial.current) {
          activeRequest.current = null
          setInitialLoading(false)
          setRefreshing(false)
        }
      }
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [items.length]
  )

  loadRef.current = loadUploadStatus

  const stopRefreshTimer = useCallback(() => {
    if (refreshTimer.current !== null) {
      window.clearTimeout(refreshTimer.current)
      refreshTimer.current = null
    }
  }, [])

  const scheduleRefresh = useCallback(() => {
    stopRefreshTimer()
    if (document.visibilityState !== 'visible') {
      return
    }

    const { queuedCount: queued, uploadingCount: uploading, waitingRetryCount: waiting } =
      latest.current.counts
    const hasActiveJobs = queued + uploading + waiting > 0
    refreshTimer.current = window.setTimeout(async () => {
      await loadRef.current({ background: true, preserveScroll: true })
      scheduleRefreshRef.current()
    }, hasActiveJobs ? 5000 : 15000)
  }, [stopRefreshTimer])

  scheduleRefreshRef.current = scheduleRefresh

  const runLoadAndSchedule = useCallback(
    (
      options: {
        background?: boolean
        cancelPrevious?: boolean
        preserveScroll?: boolean
      } = {}
    ) => {
      void loadRef.current(options).finally(() => scheduleRefreshRef.current())
    },
    []
  )

  useEffect(() => {
    void loadRef.current().then(() => scheduleRefreshRef.current())

    const handleVisibilityChange = () => {
      if (document.visibilityState === 'visible') {
        runLoadAndSchedule({ background: true, preserveScroll: true })
      } else {
        stopRefreshTimer()
      }
    }

    document.addEventListener('visibilitychange', handleVisibilityChange)
    return () => {
      document.removeEventListener('visibilitychange', handleVisibilityChange)
      stopRefreshTimer()
      if (searchTimer.current !== null) {
        window.clearTimeout(searchTimer.current)
      }
      activeRequest.current?.abort()
      activeRequest.current = null
      resumeAbortRef.current?.abort()
      resumeAbortRef.current = null
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Re-query when the page size changes (viewpoint crossed the wide desktop breakpoint).
  const previousPageSize = useRef(pageSize)
  useEffect(() => {
    if (previousPageSize.current === pageSize) {
      return
    }
    previousPageSize.current = pageSize
    setCurrentPage(1)
    runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pageSize])

  async function uploadTask(task: UploadTaskItem) {
    const id = task.recordTaskId
    setUploadingTaskIds((prev) => {
      if (prev.has(id)) return prev
      const next = new Set(prev)
      next.add(id)
      return next
    })

    try {
      const retrying = [2, 5].includes(task.uploadStatus)
      const endpoint = retrying
        ? `/record-tasks/${id}/upload/retry`
        : `/record-tasks/${id}/upload`
      await submitJob(endpoint, undefined, {
        successMessage: '上传已提交到后台，可在顶部进度栏查看或取消',
        onSettled: () => {
          void loadRef.current({ cancelPrevious: true, preserveScroll: true })
        }
      })
    } finally {
      setUploadingTaskIds((prev) => {
        if (!prev.has(id)) return prev
        const next = new Set(prev)
        next.delete(id)
        return next
      })
    }
  }

  async function retryAllFailed() {
    const retryableCount = matchingRetryableCount
    if (retryableCount === 0) {
      toast.info('当前筛选条件下没有可重试任务')
      return
    }

    setRetryConfirmOpen(true)
  }

  async function confirmRetryAllFailed() {
    setRetryConfirmOpen(false)
    setRetryingFailed(true)

    try {
      const status =
        uploadStatusFilter !== 'all' && [2, 5].includes(Number(uploadStatusFilter))
          ? Number(uploadStatusFilter)
          : null
      await submitJob(
        '/record-tasks/upload/retry',
        {
          uploadStatus: status,
          query: taskSearch.trim() || null
        },
        {
          successMessage: '批量重试已提交到后台，可在顶部进度栏查看或取消',
          onSettled: () => {
            void loadRef.current({ cancelPrevious: true, preserveScroll: true })
          }
        }
      )
    } finally {
      setRetryingFailed(false)
    }
  }

  async function uploadAllPending() {
    const pendingItems = items.filter((item) => item.uploadStatus === 0)
    if (pendingItems.length === 0) {
      toast.info('当前页没有待上传的任务')
      return
    }

    setUploadingAllPending(true)

    try {
      await submitJob(
        '/record-tasks/upload/batch',
        { taskIds: pendingItems.map((item) => item.recordTaskId) },
        {
          successMessage: `已提交 ${pendingItems.length} 个待上传任务，可在顶部进度栏查看或取消`,
          onSettled: () => {
            void loadRef.current({ cancelPrevious: true, preserveScroll: true })
          }
        }
      )
    } finally {
      setUploadingAllPending(false)
    }
  }

  async function resumeQueue() {
    if (resumingQueue) return
    resumeAbortRef.current?.abort()
    const controller = new AbortController()
    resumeAbortRef.current = controller
    resumeCancelledByUserRef.current = false
    setResumingQueue(true)
    try {
      const { data } = await apiClient.post<UploadQueueHealth>(
        '/upload-queue/openlist/resume',
        undefined,
        { signal: controller.signal }
      )
      if (controller.signal.aborted) {
        return
      }
      setQueueHealth(data)
      toast.success(`${providerName} 认证成功，上传队列已恢复`)
      await loadRef.current({ cancelPrevious: true, preserveScroll: true })
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        if (resumeCancelledByUserRef.current) {
          toast.info('已取消验证')
        }
        return
      }
      toast.error(getApiErrorMessage(error, `${providerName} 仍不可用，请检查账号、密码和限流状态`))
    } finally {
      if (resumeAbortRef.current === controller) {
        resumeAbortRef.current = null
        setResumingQueue(false)
      }
    }
  }

  function cancelResumeQueue() {
    resumeCancelledByUserRef.current = true
    resumeAbortRef.current?.abort()
  }

  function handleFilterChange(value: string) {
    setUploadStatusFilter(value)
    setCurrentPage(1)
    latest.current.uploadStatusFilter = value
    latest.current.currentPage = 1
    runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })
  }

  function handleSearchChange(value: string) {
    setTaskSearch(value)
    latest.current.taskSearch = value
    if (searchTimer.current !== null) {
      window.clearTimeout(searchTimer.current)
    }
    searchTimer.current = window.setTimeout(() => {
      setCurrentPage(1)
      latest.current.currentPage = 1
      runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })
    }, 350)
  }

  function handlePageChange(page: number) {
    const nextPage = Math.min(Math.max(1, page), totalPages)
    setCurrentPage(nextPage)
    latest.current.currentPage = nextPage
    void loadRef.current({ cancelPrevious: true, preserveScroll: false }).then(() => {
      document.querySelector('.upload-card')?.scrollIntoView({ block: 'start' })
    })
  }

  function openDetail(task: UploadTaskItem) {
    void navigate({ to: '/record-tasks/$id', params: { id: task.recordTaskId } })
  }

  function clearFilters() {
    setTaskSearch('')
    setUploadStatusFilter('all')
    setCurrentPage(1)
    latest.current.taskSearch = ''
    latest.current.uploadStatusFilter = 'all'
    latest.current.currentPage = 1
    runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })
  }

  const hasFilters = taskSearch.trim() !== '' || uploadStatusFilter !== 'all'
  const providerName =
    items.find((item) => item.lastUploadProvider?.trim())?.lastUploadProvider?.trim() || 'OpenList'

  const healthTitle =
    queueHealth.state === 'RateLimited'
      ? `${providerName} 正在限流`
      : queueHealth.state === 'Disabled'
        ? '上传队列已暂停'
        : `${providerName} 认证需要处理`

  const healthPillLabel =
    queueHealth.state === 'RateLimited'
      ? `${providerName} 限流中`
      : queueHealth.state === 'Disabled'
        ? '上传队列已暂停'
        : `${providerName} 认证异常`

  const extractPrimaryReason = (reason?: string | null) => {
    const trimmed = reason?.trim() ?? ''
    if (!trimmed) {
      return queueHealth.state === 'RateLimited'
        ? `${providerName} 请求触发限流。`
        : queueHealth.state === 'Disabled'
          ? '上传队列当前已暂停。'
          : `${providerName} 认证失效，需要重新验证。`
    }
    const match = trimmed.match(/^.+?[。！？!\n]/)
    if (match) return match[0].trim()
    const dotIndex = trimmed.indexOf('. ')
    return dotIndex > 0 ? trimmed.slice(0, dotIndex + 1).trim() : trimmed
  }

  const healthPrimaryReason = extractPrimaryReason(queueHealth.reason)

  const shouldShowRowError = (row: UploadTaskItem) => {
    const msg = row.uploadErrorMessage?.trim()
    if (!msg) return false
    if (queueHealth.isPaused && row.uploadStatus === 5) {
      const normalizedMsg = msg.replace(/[。！!.\s]+$/g, '')
      const normalizedReason = healthPrimaryReason.replace(/[。！!.\s]+$/g, '')
      const matchesPrimaryReason =
        Boolean(normalizedReason) &&
        (normalizedMsg.includes(normalizedReason) || normalizedReason.includes(normalizedMsg))
      const matchesQueuePauseError =
        /队列已.*暂停|全局暂停|暂停期间/i.test(msg) ||
        (queueHealth.state === 'RateLimited' &&
          /限流|请求过多|过于频繁|频率|rate\s*limit|too many|429|throttl/i.test(msg)) ||
        (queueHealth.state === 'AuthenticationBlocked' &&
          /认证|登录|凭据|密码|token|auth|401|403/i.test(msg))
      if (matchesPrimaryReason || matchesQueuePauseError) {
        return false
      }
    }
    return true
  }

  const healthStats = useMemo(
    () => [
      { label: '已完成', value: succeededCount, icon: CircleCheck, filterValue: '1' },
      { label: '待上传', value: notUploadedCount, icon: Upload, filterValue: '0' },
      { label: '队列处理中', value: queuedCount + uploadingCount, icon: CloudUpload, filterValue: '3' },
      {
        label: '需要处理',
        value: failedCount + failedArtifactCount + waitingRetryCount,
        icon: CircleX,
        filterValue: '2'
      }
    ],
    [succeededCount, notUploadedCount, queuedCount, uploadingCount, failedCount, failedArtifactCount, waitingRetryCount]
  )

  return (
    <Main className='space-y-4 sm:space-y-6'>
      <PageHeader
        title='上传任务'
        badge={
          queueHealth.isPaused ? (
            <HeaderStatusPill
              label={healthPillLabel}
              title={healthTitle}
              description={
                <>
                  {healthPrimaryReason}
                  {queueHealth.retryAt && (
                    <span className='mt-1 block tabular-nums'>
                      预计可重试：{formatDate(queueHealth.retryAt)}
                    </span>
                  )}
                </>
              }
              tone='warning'
            />
          ) : undefined
        }
        actions={
          <>
            {queueHealth.isPaused && queueHealth.state !== 'Disabled' && (
              <div className='inline-flex items-center gap-1.5'>
                <Button
                  variant='outline'
                  className='h-8 border-amber-500/40 px-2.5 text-amber-700 hover:bg-amber-500/10 hover:text-amber-700 sm:h-9 sm:px-3 dark:text-amber-300'
                  aria-label={resumingQueue ? '正在验证' : '验证并恢复队列'}
                  disabled={resumingQueue}
                  onClick={() => void resumeQueue()}
                >
                  {resumingQueue ? (
                    <Loader2 className='size-4 animate-spin' />
                  ) : (
                    <RotateCcw className='size-4' />
                  )}
                  {resumingQueue ? (
                    '正在验证…'
                  ) : (
                    <span>
                      <span className='hidden sm:inline'>验证并</span>恢复队列
                    </span>
                  )}
                </Button>
                {resumingQueue && (
                  <Button
                    variant='ghost'
                    size='sm'
                    className='h-8 px-2 text-muted-foreground hover:text-foreground sm:h-9'
                    onClick={cancelResumeQueue}
                  >
                    <X className='size-3.5' />
                    取消
                  </Button>
                )}
              </div>
            )}
            <Button
              variant='outline'
              className='size-8 px-0 sm:h-9 sm:w-auto sm:px-3'
              disabled={refreshing}
              onClick={() => runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })}
            >
              <RefreshCw className={refreshing ? 'size-4 animate-spin' : 'size-4'} />
              <span className='sr-only sm:not-sr-only'>刷新</span>
            </Button>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })}
          retrying={refreshing}
        />
      )}

      <StatsStrip className='sm:grid-cols-2 lg:grid-cols-4'>
        {healthStats.map((stat) => (
          <StatsStripItem
            key={stat.label}
            label={stat.label}
            value={stat.value}
            icon={stat.icon}
            active={uploadStatusFilter === stat.filterValue}
            onClick={() =>
              handleFilterChange(uploadStatusFilter === stat.filterValue ? 'all' : stat.filterValue)
            }
          />
        ))}
      </StatsStrip>

      <Card className='upload-card gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-2.5 border-b px-3 py-2.5 sm:gap-3 sm:px-5 sm:py-4 xl:flex-row xl:items-center'>
          <div className='flex flex-1 items-center gap-1.5 sm:flex-wrap sm:gap-2'>
            <SearchInput
              value={taskSearch}
              onChange={handleSearchChange}
              placeholder='搜索直播间、任务、文件或远端路径'
              className='min-w-0 flex-1 sm:w-80 sm:flex-none'
            />
            <Select value={uploadStatusFilter} onValueChange={handleFilterChange}>
              <SelectTrigger className='w-[92px] shrink-0 sm:w-[132px]' aria-label='上传状态筛选'>
                <SelectValue placeholder='全部状态' />
              </SelectTrigger>
              <SelectContent>
                {FILTER_OPTIONS.map((opt) => (
                  <SelectItem key={opt.value} value={opt.value}>
                    {opt.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button
                  variant='outline'
                  size='sm'
                  className='h-9 shrink-0 px-2.5 sm:hidden'
                  aria-label='批量操作'
                >
                  <MoreHorizontal className='size-4' />
                  操作
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align='end'>
                <DropdownMenuItem
                  disabled={uploadingAllPending}
                  onClick={() => void uploadAllPending()}
                >
                  {uploadingAllPending ? (
                    <Loader2 className='size-4 animate-spin' />
                  ) : (
                    <Upload className='size-4' />
                  )}
                  上传本页待上传
                </DropdownMenuItem>
                <DropdownMenuItem
                  disabled={retryingFailed}
                  onClick={() => void retryAllFailed()}
                >
                  {retryingFailed ? (
                    <Loader2 className='size-4 animate-spin' />
                  ) : (
                    <RotateCcw className='size-4' />
                  )}
                  重试全部匹配
                </DropdownMenuItem>
                {hasFilters && (
                  <DropdownMenuItem onClick={clearFilters}>
                    <X className='size-4' />
                    重置筛选
                  </DropdownMenuItem>
                )}
              </DropdownMenuContent>
            </DropdownMenu>
            {hasFilters && (
              <Button
                variant='ghost'
                className='hidden px-2.5 sm:inline-flex'
                onClick={clearFilters}
              >
                重置
                <X className='size-3.5' />
              </Button>
            )}
          </div>
          <div className='hidden flex-wrap items-center gap-2 sm:flex'>
            <span className='text-xs text-muted-foreground tabular-nums xl:mr-auto'>
              本页 {filteredItems.length} / 共 {totalCount}
            </span>
            <Button
              variant='outline'
              disabled={uploadingAllPending}
              onClick={() => void uploadAllPending()}
            >
              {uploadingAllPending ? (
                <Loader2 className='size-4 animate-spin' />
              ) : (
                <Upload className='size-4' />
              )}
              上传本页待上传
            </Button>
            <Button
              variant='outline'
              className='border-amber-500/40 text-amber-700 hover:bg-amber-500/10 hover:text-amber-700 dark:text-amber-300'
              disabled={retryingFailed}
              onClick={() => void retryAllFailed()}
            >
              {retryingFailed ? (
                <Loader2 className='size-4 animate-spin' />
              ) : (
                <RotateCcw className='size-4' />
              )}
              重试全部匹配
            </Button>
          </div>
        </div>

        {initialLoading && items.length === 0 ? (
          <div className='space-y-2 p-4'>
            {Array.from({ length: 6 }).map((_, index) => (
              <Skeleton key={index} className='h-14 w-full rounded-lg' />
            ))}
          </div>
        ) : filteredItems.length === 0 ? (
          <div className='p-4'>
            <EmptyState
              title={hasFilters ? '没有匹配的上传任务' : '暂无上传任务'}
              actionText={hasFilters ? '清除筛选' : undefined}
              onAction={hasFilters ? clearFilters : undefined}
            />
          </div>
        ) : (
          <>
            {!isWideDesktop ? (
              <div className='grid min-w-0 gap-3 p-3 sm:p-4'>
                {filteredItems.map((row) => {
                  const isRowUploading = uploadingTaskIds.has(row.recordTaskId)
                  return (
                  <article
                    key={row.recordTaskId}
                    className='upload-item-card grid min-w-0 gap-3 overflow-hidden rounded-xl border bg-card p-3.5 sm:p-4'
                  >
                    <div className='flex min-w-0 items-start justify-between gap-3'>
                      <div className='grid min-w-0 gap-0.5'>
                        <strong className='truncate text-sm font-semibold'>{row.liveRoomTitle}</strong>
                        <span className='inline-flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                          <PlatformMark name={platformLabelMap[row.platform] ?? '--'} />·{' '}
                          {row.roomId} · #{row.segmentIndex}
                        </span>
                      </div>
                      <StatusBadge
                        size='sm'
                        label={uploadStatusLabelMap[row.uploadStatus]}
                        status={row.uploadStatus}
                        context='upload'
                      />
                    </div>

                    <div className='min-w-0 overflow-hidden rounded-lg bg-muted/40 p-2.5'>
                      <div className='font-mono text-xs break-all text-muted-foreground'>
                        {row.filePath || '--'}
                      </div>
                      <div className='mt-1 text-xs font-medium'>
                        {formatFileSize(row.fileSizeBytes)}
                      </div>
                    </div>

                    {isUploadInProgress(row) && (
                      <div className='grid min-w-0 gap-1.5'>
                        <div className='h-1.5 w-full overflow-hidden rounded-full bg-muted'>
                          <div
                            className='h-full rounded-full bg-primary transition-all'
                            style={{
                              width: `${Math.max(0, Math.min(100, Math.round(row.uploadProgressPercent || 0)))}%`
                            }}
                          />
                        </div>
                        <span className='text-xs text-muted-foreground tabular-nums'>
                          {formatProgress(row.uploadProgressPercent)} · 第{' '}
                          {row.uploadAttemptCount || 0} 次
                        </span>
                      </div>
                    )}

                    {shouldShowRowError(row) && (
                      <div className='min-w-0 overflow-hidden rounded-lg bg-destructive/10 px-3 py-2 text-xs break-words text-destructive'>
                        {row.uploadErrorMessage}
                      </div>
                    )}

                    {(row.remoteVideoPath || row.lastUploadedAt) && (
                      <div className='grid grid-cols-2 gap-2 text-xs'>
                        <div className='min-w-0'>
                          <div className='text-muted-foreground'>远端路径</div>
                          <div className='mt-0.5 font-mono text-xs break-all'>
                            {row.remoteVideoPath || '--'}
                          </div>
                        </div>
                        <div className='min-w-0'>
                          <div className='text-muted-foreground'>上传时间</div>
                          <div className='mt-0.5'>
                            {row.lastUploadProvider || '--'} · {formatDate(row.lastUploadedAt)}
                          </div>
                        </div>
                      </div>
                    )}

                    <div className='flex items-center gap-2 pt-1'>
                      <Button size='sm' variant='outline' className='flex-1' onClick={() => openDetail(row)}>
                        查看详情
                      </Button>
                      {canUpload(row) && (
                        <Button
                          size='sm'
                          className='flex-1'
                          disabled={isRowUploading}
                          onClick={() => void uploadTask(row)}
                        >
                          {isRowUploading && <Loader2 className='size-3.5 animate-spin' />}
                          {[2, 5].includes(row.uploadStatus) ? '立即重试' : '立即上传'}
                        </Button>
                      )}
                    </div>
                  </article>
                  )
                })}
              </div>
            ) : (
              <div className='overflow-x-auto'>
                <Table className='w-full table-fixed'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='w-[22%] ps-4'>任务</TableHead>
                      <TableHead className='w-[20%]'>状态与进度</TableHead>
                      <TableHead className='w-[22%]'>本地文件</TableHead>
                      <TableHead className='w-[20%]'>远端结果</TableHead>
                      <TableHead className='w-[128px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {filteredItems.map((row) => {
                      const isRowUploading = uploadingTaskIds.has(row.recordTaskId)
                      return (
                      <TableRow key={row.recordTaskId} className='align-top'>
                        <TableCell className='ps-4'>
                          <div className='line-clamp-2 text-sm leading-snug font-medium break-words' title={row.liveRoomTitle}>
                            {row.liveRoomTitle}
                          </div>
                          <div className='mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                            <PlatformMark name={platformLabelMap[row.platform] ?? '--'} />·{' '}
                            <span className='font-mono'>{row.roomId}</span>
                            <span>· #{row.segmentIndex}</span>
                          </div>
                        </TableCell>
                        <TableCell>
                          <StatusBadge
                            size='sm'
                            label={uploadStatusLabelMap[row.uploadStatus]}
                            status={row.uploadStatus}
                            context='upload'
                          />
                          {isUploadInProgress(row) && (
                            <div className='mt-2 space-y-1'>
                              <div className='h-1.5 w-28 overflow-hidden rounded-full bg-muted'>
                                <div
                                  className='h-full rounded-full bg-primary transition-all'
                                  style={{
                                    width: `${Math.max(0, Math.min(100, Math.round(row.uploadProgressPercent || 0)))}%`
                                  }}
                                />
                              </div>
                              <div className='text-xs text-muted-foreground tabular-nums'>
                                {formatProgress(row.uploadProgressPercent)} · 第{' '}
                                {row.uploadAttemptCount || 0} 次
                              </div>
                              {row.nextUploadAttemptAt && (
                                <div className='text-xs text-muted-foreground'>
                                  下次：{formatDate(row.nextUploadAttemptAt)}
                                </div>
                              )}
                            </div>
                          )}
                          {shouldShowRowError(row) && (
                            <div className='mt-1.5 line-clamp-3 text-xs leading-relaxed break-words text-destructive' title={row.uploadErrorMessage}>
                              {row.uploadErrorMessage}
                            </div>
                          )}
                        </TableCell>
                        <TableCell>
                          <div className='font-mono text-xs leading-relaxed break-all text-muted-foreground'>
                            {row.filePath || '--'}
                          </div>
                          <div className='mt-1 text-xs font-medium tabular-nums'>
                            {formatFileSize(row.fileSizeBytes)}
                          </div>
                        </TableCell>
                        <TableCell>
                          <div className='font-mono text-xs leading-relaxed break-all text-muted-foreground'>
                            {row.remoteVideoPath || '--'}
                          </div>
                          <div className='mt-1 text-xs text-muted-foreground'>
                            {row.lastUploadProvider || '--'} · {formatDate(row.lastUploadedAt)}
                          </div>
                        </TableCell>
                        <TableCell className='pe-4 whitespace-nowrap'>
                          <div className='flex items-center justify-end gap-1.5'>
                            <Button size='sm' variant='outline' onClick={() => openDetail(row)}>
                              查看
                            </Button>
                            {canUpload(row) && (
                              <Button
                                size='sm'
                                disabled={isRowUploading}
                                onClick={() => void uploadTask(row)}
                              >
                                {isRowUploading && <Loader2 className='size-3.5 animate-spin' />}
                                {[2, 5].includes(row.uploadStatus) ? '重试' : '上传'}
                              </Button>
                            )}
                          </div>
                        </TableCell>
                      </TableRow>
                      )
                    })}
                  </TableBody>
                </Table>
              </div>
            )}

            {totalPages > 1 && (
              <div className='border-t px-4 py-3'>
                <PaginationBar
                  page={currentPage}
                  totalPages={totalPages}
                  onPageChange={handlePageChange}
                />
              </div>
            )}
          </>
        )}
      </Card>

      <ConfirmDialog
        open={retryConfirmOpen}
        onOpenChange={(open) => setRetryConfirmOpen(open)}
        title='重试全部匹配任务'
        desc={`重试全部 ${matchingRetryableCount} 个匹配任务（不受分页限制）。`}
        confirmText='确认重试'
        cancelBtnText='取消'
        destructive
        handleConfirm={() => void confirmRetryAllFailed()}
      />
    </Main>
  )
}
