import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  AlertCircle,
  CircleCheck,
  CircleX,
  CloudUpload,
  RefreshCw,
  Search,
  Upload
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useViewport } from '@/hooks/use-viewport'
import { Main } from '@/components/layout/main'
import { PageHeader, StatsStrip, StatsStripItem } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { StatusBadge } from '@/components/status-badge'
import { PaginationBar } from '@/components/pagination-bar'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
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
    : '-'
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
  const { isWideDesktop } = useViewport()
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
  const [uploadingTaskId, setUploadingTaskId] = useState<string | null>(null)
  const [retryingFailed, setRetryingFailed] = useState(false)
  const [uploadingAllPending, setUploadingAllPending] = useState(false)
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
    setUploadingTaskId(task.recordTaskId)

    try {
      const retrying = [2, 5].includes(task.uploadStatus)
      const endpoint = retrying
        ? `/record-tasks/${task.recordTaskId}/upload/retry`
        : `/record-tasks/${task.recordTaskId}/upload`
      await submitJob(endpoint, undefined, {
        successMessage: '上传已提交到后台，可在进度卡片中查看或取消。',
        onSettled: () => {
          void loadRef.current({ cancelPrevious: true, preserveScroll: true })
        }
      })
    } finally {
      setUploadingTaskId(null)
    }
  }

  async function retryAllFailed() {
    const retryableCount = matchingRetryableCount
    if (retryableCount === 0) {
      toast.info('当前筛选条件下没有可重试任务。')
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
          successMessage: '批量重试已提交到后台，可在进度卡片中查看或取消。',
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
      toast.info('当前没有待上传的任务。')
      return
    }

    setUploadingAllPending(true)
    let submittedCount = 0

    try {
      // Each item becomes its own cancellable background job instead of one long blocking loop.
      for (const item of pendingItems) {
        const job = await submitJob(`/record-tasks/${item.recordTaskId}/upload`, undefined, {
          successMessage: '启动成功',
          onSettled: () => {
            void loadRef.current({ cancelPrevious: true, preserveScroll: true })
          }
        })

        if (job) {
          submittedCount += 1
        }
      }

      if (submittedCount > 0) {
        toast.success(
          `批量上传已提交 ${submittedCount}/${pendingItems.length} 个后台任务，可在进度卡片中逐个取消。`
        )
      } else {
        toast.warning(
          `批量上传已提交 ${submittedCount}/${pendingItems.length} 个后台任务，可在进度卡片中逐个取消。`
        )
      }
      await loadRef.current({ cancelPrevious: true, preserveScroll: true })
    } finally {
      setUploadingAllPending(false)
    }
  }

  async function resumeQueue() {
    try {
      const { data } = await apiClient.post<UploadQueueHealth>('/upload-queue/openlist/resume')
      setQueueHealth(data)
      toast.success('OpenList 认证成功，上传队列已恢复。')
      await loadRef.current({ cancelPrevious: true, preserveScroll: true })
    } catch (error) {
      toast.error(getApiErrorMessage(error, 'OpenList 仍不可用，请检查账号、密码和限流状态。'))
    }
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

  const healthTitle =
    queueHealth.state === 'RateLimited'
      ? 'OpenList 正在限流'
      : queueHealth.state === 'Disabled'
        ? '上传队列已暂停'
        : 'OpenList 认证需要处理'

  const healthStats = useMemo(
    () => [
      { label: '已完成', value: succeededCount, icon: CircleCheck },
      { label: '待上传', value: notUploadedCount, icon: Upload },
      { label: '队列处理中', value: queuedCount + uploadingCount, icon: CloudUpload },
      {
        label: '需要处理',
        value: failedCount + failedArtifactCount + waitingRetryCount,
        icon: CircleX
      }
    ],
    [succeededCount, notUploadedCount, queuedCount, uploadingCount, failedCount, failedArtifactCount, waitingRetryCount]
  )

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='上传任务'
        actions={
          <Button
            variant='outline'
            disabled={refreshing}
            onClick={() => runLoadAndSchedule({ cancelPrevious: true, preserveScroll: true })}
          >
            <RefreshCw className={refreshing ? 'animate-spin' : 'size-4'} />
            刷新
          </Button>
        }
      />

      {loadError && (
        <Alert variant='destructive'>
          <AlertCircle className='size-4' />
          <AlertTitle>加载失败</AlertTitle>
          <AlertDescription>{loadError}</AlertDescription>
        </Alert>
      )}

      {queueHealth.isPaused && (
        <div
          className='flex flex-col gap-3 rounded-xl border border-amber-500/30 bg-amber-500/[0.07] px-4 py-3.5 sm:flex-row sm:items-center sm:justify-between'
          role='status'
        >
          <div className='flex min-w-0 items-start gap-3'>
            <span className='mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-lg bg-amber-500/15 text-amber-600 dark:text-amber-400'>
              <AlertCircle className='size-4' />
            </span>
            <div className='min-w-0 space-y-0.5'>
              <strong className='block text-sm font-semibold'>{healthTitle}</strong>
              <p className='text-xs text-muted-foreground'>
                {queueHealth.reason || '队列已停止发起新请求，任务重试次数不会继续消耗。'}
                {queueHealth.retryAt && (
                  <> · 预计可重试 {formatDate(queueHealth.retryAt)}</>
                )}
              </p>
            </div>
          </div>
          {queueHealth.state !== 'Disabled' && (
            <Button size='sm' onClick={() => void resumeQueue()}>
              验证并恢复队列
            </Button>
          )}
        </div>
      )}

      <StatsStrip className='sm:grid-cols-2 lg:grid-cols-4'>
        {healthStats.map((stat) => (
          <StatsStripItem key={stat.label} {...stat} />
        ))}
      </StatsStrip>

      <Card className='upload-card gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-3 border-b px-5 py-4 xl:flex-row xl:items-center'>
          <div className='flex flex-1 flex-wrap items-center gap-2'>
            <div className='relative w-full sm:w-80'>
              <Search className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                value={taskSearch}
                onChange={(event) => handleSearchChange(event.target.value)}
                placeholder='搜索直播间、任务、文件或远端路径'
                className='ps-8'
              />
            </div>
            <Select value={uploadStatusFilter} onValueChange={handleFilterChange}>
              <SelectTrigger className='w-[132px]' aria-label='上传状态筛选'>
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
          </div>
          <div className='flex flex-wrap items-center gap-2'>
            <span className='text-xs text-muted-foreground tabular-nums xl:mr-auto'>
              本页 {filteredItems.length} / 共 {totalCount}
            </span>
            <Button
              variant='outline'
              size='sm'
              disabled={uploadingAllPending}
              onClick={() => void uploadAllPending()}
            >
              上传本页待上传
            </Button>
            <Button
              variant='outline'
              size='sm'
              className='border-amber-500/40 text-amber-700 hover:text-amber-700 dark:text-amber-300'
              disabled={retryingFailed}
              onClick={() => void retryAllFailed()}
            >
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
            <EmptyState title={items.length === 0 ? '暂无上传任务' : '没有匹配的上传任务'} />
          </div>
        ) : (
          <>
            {!isWideDesktop ? (
              <div className='grid gap-3 p-4'>
                {filteredItems.map((row) => (
                  <article
                    key={row.recordTaskId}
                    className='upload-item-card grid gap-3 rounded-xl border bg-card p-4'
                  >
                    <div className='flex items-start justify-between gap-3'>
                      <div className='grid min-w-0 gap-0.5'>
                        <strong className='truncate text-sm font-semibold'>{row.liveRoomTitle}</strong>
                        <span className='inline-flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                          <PlatformMark name={platformLabelMap[row.platform] ?? '-'} />·{' '}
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

                    <div className='rounded-lg bg-muted/40 p-2.5'>
                      <div className='font-mono text-xs break-all text-muted-foreground'>
                        {row.filePath || '-'}
                      </div>
                      <div className='mt-1 text-xs font-medium'>
                        {formatFileSize(row.fileSizeBytes)}
                      </div>
                    </div>

                    {isUploadInProgress(row) && (
                      <div className='grid gap-1.5'>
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

                    {row.uploadErrorMessage && (
                      <div className='rounded-lg bg-destructive/10 px-3 py-2 text-xs break-words text-destructive'>
                        {row.uploadErrorMessage}
                      </div>
                    )}

                    {(row.remoteVideoPath || row.lastUploadedAt) && (
                      <div className='grid grid-cols-2 gap-2 text-xs'>
                        <div className='min-w-0'>
                          <div className='text-muted-foreground'>远端路径</div>
                          <div className='mt-0.5 font-mono text-xs break-all'>
                            {row.remoteVideoPath || '-'}
                          </div>
                        </div>
                        <div className='min-w-0'>
                          <div className='text-muted-foreground'>上传时间</div>
                          <div className='mt-0.5'>
                            {row.lastUploadProvider || '-'} · {formatDate(row.lastUploadedAt)}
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
                          disabled={uploadingTaskId === row.recordTaskId}
                          onClick={() => void uploadTask(row)}
                        >
                          {[2, 5].includes(row.uploadStatus) ? '立即重试' : '立即上传'}
                        </Button>
                      )}
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              <div className='overflow-x-auto'>
                <Table className='min-w-[900px] table-fixed'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='w-[22%] ps-4'>任务</TableHead>
                      <TableHead className='w-[18%]'>状态与进度</TableHead>
                      <TableHead className='w-[23%]'>本地文件</TableHead>
                      <TableHead className='w-[23%]'>远端结果</TableHead>
                      <TableHead className='w-[136px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {filteredItems.map((row) => (
                      <TableRow key={row.recordTaskId} className='align-top'>
                        <TableCell className='ps-4'>
                          <div className='text-sm font-medium'>{row.liveRoomTitle}</div>
                          <div className='mt-0.5 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                            <PlatformMark name={platformLabelMap[row.platform] ?? '-'} />·{' '}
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
                          {row.uploadErrorMessage && (
                            <div className='mt-1.5 max-w-[220px] text-xs leading-relaxed break-words text-destructive'>
                              {row.uploadErrorMessage}
                            </div>
                          )}
                        </TableCell>
                        <TableCell>
                          <div className='font-mono text-xs break-all text-muted-foreground'>
                            {row.filePath || '-'}
                          </div>
                          <div className='mt-1 text-xs'>{formatFileSize(row.fileSizeBytes)}</div>
                        </TableCell>
                        <TableCell>
                          <div className='font-mono text-xs break-all text-muted-foreground'>
                            {row.remoteVideoPath || '-'}
                          </div>
                          <div className='mt-1 text-xs text-muted-foreground'>
                            {row.lastUploadProvider || '-'} · {formatDate(row.lastUploadedAt)}
                          </div>
                        </TableCell>
                        <TableCell className='pe-4'>
                          <div className='flex items-center justify-end gap-1.5'>
                            <Button size='sm' variant='outline' onClick={() => openDetail(row)}>
                              查看
                            </Button>
                            {canUpload(row) && (
                              <Button
                                size='sm'
                                disabled={uploadingTaskId === row.recordTaskId}
                                onClick={() => void uploadTask(row)}
                              >
                                {[2, 5].includes(row.uploadStatus) ? '重试' : '上传'}
                              </Button>
                            )}
                          </div>
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </div>
            )}

            <div className='border-t px-4 py-3'>
              <PaginationBar
                page={currentPage}
                totalPages={totalPages}
                onPageChange={handlePageChange}
              />
            </div>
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
