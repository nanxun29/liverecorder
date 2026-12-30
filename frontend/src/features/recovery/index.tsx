import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { toast } from 'sonner'
import {
  ArrowUpRight,
  ChevronDown,
  HardDrive,
  Loader2,
  RefreshCw,
  RotateCcw,
  Search,
  Trash2
} from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useIsMobile } from '@/hooks/use-mobile'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { HintTooltip, LoadErrorAlert } from '@/components/page-error-alert'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { StatusBadge } from '@/components/status-badge'
import { PaginationBar } from '@/components/pagination-bar'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Collapsible,
  CollapsibleContent,
  CollapsibleTrigger
} from '@/components/ui/collapsible'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Tabs,
  TabsContent,
  TabsList,
  TabsTrigger
} from '@/components/ui/tabs'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import type {
  OrphanArtifactCleanupRequest,
  OrphanArtifactCleanupResult,
  OrphanArtifactScanResult,
  RecoverableLiveRoom,
  RecordingFailureItem,
  RecordingFailureListResponse,
  RecoveryOverview
} from '@/types'
import {
  autoStartDecisionLabelMap,
  formatAutoStartDecisionSummary
} from '@/types'
import { formatDate, formatDurationSeconds, formatFileSize } from '@/lib/format'
import { cn } from '@/lib/utils'

const ORPHAN_CATEGORY_OPTIONS = [
  { key: 'tempFiles', label: '临时转码/修复文件' },
  { key: 'recoveryBackups', label: '合并备份目录' },
  { key: 'orphanThumbnails', label: '孤立缩略图' },
  { key: 'orphanMediaFiles', label: '未关联媒体文件' }
] as const

const ORPHAN_CATEGORY_LABEL_MAP: Record<string, string> = {
  tempFiles: '临时转码/修复文件',
  recoveryBackups: '合并备份目录',
  orphanThumbnails: '孤立缩略图',
  orphanMediaFiles: '未关联媒体文件',
  emptyDirectories: '空目录'
}

const DEFAULT_ORPHAN_CATEGORIES = ['tempFiles', 'recoveryBackups', 'orphanThumbnails']

const RECORDING_FAILURE_KINDS = [
  { label: '全部原因', value: 'all' },
  { label: '异常退出分片', value: 'ReadableFragment' },
  { label: '短分片', value: 'TooShort' },
  { label: '媒体不可读', value: 'UnreadableMedia' },
  { label: '封装或收尾失败', value: 'FinalizationFailed' },
  { label: '文件缺失', value: 'MissingMedia' },
  { label: '直播离线', value: 'SourceOffline' },
  { label: '未取得播放地址', value: 'StreamUrlUnavailable' },
  { label: '待检测', value: 'Unknown' }
]

const SEVERE_FAILURE_KINDS = new Set([
  'MissingMedia',
  'UnreadableMedia',
  'FinalizationFailed',
  'StreamUrlUnavailable'
])

function failureBadgeStatus(item: RecordingFailureItem) {
  if (item.isRepairing) return 'processing'
  if (SEVERE_FAILURE_KINDS.has(item.failureKind)) return 'error'
  return 'warn'
}

function autoStartDecisionLabel(code?: string) {
  if (!code) {
    return '未记录'
  }

  return autoStartDecisionLabelMap[code] ?? code
}

function autoStartDecisionSummary(item: RecoverableLiveRoom) {
  return formatAutoStartDecisionSummary(item.lastAutoStartDecisionCode, item.lastAutoStartDecisionSummary)
}

function autoStartDecisionStatus(code?: string) {
  if (code === 'started') return 'started'
  if (code === 'failed_startup' || code === 'poll_failed') return 'error'
  if (
    code === 'skipped_storage' ||
    code === 'skipped_active_session' ||
    code === 'skipped_debounce' ||
    code === 'poll_failed_transient'
  ) {
    return 'warn'
  }
  return 'info'
}

function liveRoomTitle(item: RecoverableLiveRoom) {
  return item.title || item.anchorName || item.roomId
}

export function RecoveryPage() {
  const { submitJob } = useJobSubmission()
  const isMobile = useIsMobile()

  const [loading, setLoading] = useState(false)
  const [retryAllLoading, setRetryAllLoading] = useState(false)
  const [retryAllConfirmOpen, setRetryAllConfirmOpen] = useState(false)
  const [pendingKeys, setPendingKeys] = useState<Set<string>>(() => new Set())
  const [loadError, setLoadError] = useState('')
  const [overview, setOverview] = useState<RecoveryOverview | null>(null)
  const [recordingFailures, setRecordingFailures] = useState<RecordingFailureItem[]>([])
  const [recordingFailureTotal, setRecordingFailureTotal] = useState(0)
  const [recordingFailurePage, setRecordingFailurePage] = useState(1)
  const [recordingFailureKind, setRecordingFailureKind] = useState('all')
  const [recordingFailureLoading, setRecordingFailureLoading] = useState(false)
  const [pendingAccept, setPendingAccept] = useState<RecordingFailureItem | null>(null)
  const [mergedOpen, setMergedOpen] = useState(false)

  const [orphanScan, setOrphanScan] = useState<OrphanArtifactScanResult | null>(null)
  const [orphanScanning, setOrphanScanning] = useState(false)
  const [orphanCleaning, setOrphanCleaning] = useState(false)
  const [orphanCleanupConfirmOpen, setOrphanCleanupConfirmOpen] = useState(false)
  const [selectedOrphanCategories, setSelectedOrphanCategories] = useState<Set<string>>(
    () => new Set(DEFAULT_ORPHAN_CATEGORIES)
  )
  const [pruneEmptyDirectories, setPruneEmptyDirectories] = useState(true)

  const liveRooms = overview?.liveRooms ?? []
  const finalizationsCount = overview?.finalizations?.length ?? 0
  const mergedArtifacts = overview?.mergedArtifacts ?? []
  const recordingFailurePageSize = isMobile ? 8 : 20
  const pageSizeRef = useRef(recordingFailurePageSize)
  const latestFailureQueryRef = useRef({
    page: recordingFailurePage,
    kind: recordingFailureKind,
    pageSize: recordingFailurePageSize
  })
  latestFailureQueryRef.current = {
    page: recordingFailurePage,
    kind: recordingFailureKind,
    pageSize: recordingFailurePageSize
  }
  const failuresAbortRef = useRef<AbortController | null>(null)
  const failuresRequestSerialRef = useRef(0)
  const orphanScanAbortRef = useRef<AbortController | null>(null)

  const addPendingKey = useCallback((key: string) => {
    setPendingKeys((prev) => {
      if (prev.has(key)) return prev
      const next = new Set(prev)
      next.add(key)
      return next
    })
  }, [])

  const removePendingKey = useCallback((key: string) => {
    setPendingKeys((prev) => {
      if (!prev.has(key)) return prev
      const next = new Set(prev)
      next.delete(key)
      return next
    })
  }, [])

  const loadOverview = useCallback(async () => {
    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<RecoveryOverview>('/recovery')
      setOverview(data)
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '恢复中心加载失败，请稍后重试。'))
    } finally {
      setLoading(false)
    }
  }, [])

  const loadRecordingFailures = useCallback(
    async (
      page = latestFailureQueryRef.current.page,
      kind = latestFailureQueryRef.current.kind
    ) => {
      failuresAbortRef.current?.abort()
      const controller = new AbortController()
      failuresAbortRef.current = controller
      const serial = ++failuresRequestSerialRef.current
      const pageSize = latestFailureQueryRef.current.pageSize

      setRecordingFailureLoading(true)
      try {
        const { data } = await apiClient.get<RecordingFailureListResponse>(
          '/recovery/recording-failures',
          {
            params: {
              failureKind: kind !== 'all' ? kind : undefined,
              skip: (page - 1) * pageSize,
              take: pageSize
            },
            signal: controller.signal
          }
        )
        if (serial !== failuresRequestSerialRef.current) {
          return
        }
        setRecordingFailures(data.items)
        setRecordingFailureTotal(data.totalCount)
      } catch (error) {
        if (controller.signal.aborted || isRequestCancelled(error)) {
          return
        }
        toast.error(getApiErrorMessage(error, '录制失败产物加载失败'))
      } finally {
        if (serial === failuresRequestSerialRef.current) {
          failuresAbortRef.current = null
          setRecordingFailureLoading(false)
        }
      }
    },
    []
  )

  useEffect(() => {
    void Promise.all([loadOverview(), loadRecordingFailures(1, 'all')])
    return () => {
      failuresAbortRef.current?.abort()
      failuresAbortRef.current = null
      orphanScanAbortRef.current?.abort()
      orphanScanAbortRef.current = null
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (pageSizeRef.current === recordingFailurePageSize) return
    pageSizeRef.current = recordingFailurePageSize
    setRecordingFailurePage(1)
    latestFailureQueryRef.current.page = 1
    latestFailureQueryRef.current.pageSize = recordingFailurePageSize
    void loadRecordingFailures(1, latestFailureQueryRef.current.kind)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [recordingFailurePageSize])

  async function acceptRecordingArtifact(item: RecordingFailureItem, confirmShortArtifact: boolean) {
    const key = `accept:${item.recordTaskId}`
    addPendingKey(key)
    const job = await submitJob(
      `/recovery/recording-failures/${item.recordTaskId}/accept`,
      { confirmShortArtifact },
      {
        successMessage: '认领校验任务已提交，可在顶部进度栏查看或取消',
        onSettled: () => {
          removePendingKey(key)
          void Promise.all([loadOverview(), loadRecordingFailures()])
        }
      }
    )
    if (job !== null) {
      setPendingAccept((current) =>
        current?.recordTaskId === item.recordTaskId ? null : current
      )
    } else {
      removePendingKey(key)
    }
  }

  function handleAcceptClick(item: RecordingFailureItem) {
    if ((item.durationSeconds ?? 0) < 5) {
      setPendingAccept(item)
      return
    }

    void acceptRecordingArtifact(item, false)
  }

  async function repairRecordingArtifact(item: RecordingFailureItem) {
    const key = `repair:${item.recordTaskId}`
    addPendingKey(key)
    const job = await submitJob(`/recovery/recording-failures/${item.recordTaskId}/repair`, undefined, {
      successMessage: '修复任务已提交，可在顶部进度栏取消',
      onSettled: () => {
        removePendingKey(key)
        void loadRecordingFailures()
      }
    })
    if (job === null) {
      removePendingKey(key)
    }
  }

  async function retryLiveRoom(liveRoomId: string) {
    const key = `retry:${liveRoomId}`
    addPendingKey(key)
    const job = await submitJob(`/recovery/live-rooms/${liveRoomId}/retry`, undefined, {
      successMessage: '重试开录已提交，可在顶部进度栏查看或取消',
      onSettled: () => {
        removePendingKey(key)
        void loadOverview()
      }
    })
    if (job === null) {
      removePendingKey(key)
    }
  }

  async function retryAllLiveRooms() {
    setRetryAllConfirmOpen(false)
    setRetryAllLoading(true)

    try {
      await submitJob('/recovery/live-rooms/retry-all', undefined, {
        successMessage: '批量重试开录已提交，可在顶部进度栏查看或取消',
        onSettled: () => {
          void loadOverview()
        }
      })
    } finally {
      setRetryAllLoading(false)
    }
  }

  function handleRecordingFailureFilter(value: string) {
    setRecordingFailureKind(value)
    setRecordingFailurePage(1)
    latestFailureQueryRef.current.kind = value
    latestFailureQueryRef.current.page = 1
    void loadRecordingFailures(1, value)
  }

  function handleRecordingFailurePage(page: number) {
    setRecordingFailurePage(page)
    latestFailureQueryRef.current.page = page
    void loadRecordingFailures(page, latestFailureQueryRef.current.kind)
  }

  async function refreshAll() {
    await Promise.all([
      loadOverview(),
      loadRecordingFailures(recordingFailurePage, recordingFailureKind)
    ])
  }

  const scanOrphanArtifacts = useCallback(async () => {
    orphanScanAbortRef.current?.abort()
    const controller = new AbortController()
    orphanScanAbortRef.current = controller
    setOrphanScanning(true)
    try {
      const { data } = await apiClient.get<OrphanArtifactScanResult>(
        '/recovery/orphan-artifacts',
        { signal: controller.signal }
      )
      if (controller.signal.aborted) {
        return
      }
      setOrphanScan(data)
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        return
      }
      toast.error(getApiErrorMessage(error, '扫描磁盘残余失败，请稍后重试'))
    } finally {
      if (orphanScanAbortRef.current === controller) {
        orphanScanAbortRef.current = null
        setOrphanScanning(false)
      }
    }
  }, [])

  function toggleOrphanCategory(category: string, checked: boolean) {
    setSelectedOrphanCategories((prev) => {
      const next = new Set(prev)
      if (checked) {
        next.add(category)
      } else {
        next.delete(category)
      }
      return next
    })
  }

  const orphanCategoryStats = new Map(
    (orphanScan?.categories ?? []).map((item) => [item.category, item])
  )
  const selectedOrphanSummary = Array.from(selectedOrphanCategories).reduce(
    (acc, key) => {
      const stat = orphanCategoryStats.get(key)
      if (stat) {
        acc.count += stat.count
        acc.bytes += stat.totalBytes
      }
      return acc
    },
    { count: 0, bytes: 0 }
  )
  const hasOrphanFindings = Boolean(
    orphanScan && (orphanScan.totalFileCount > 0 || orphanScan.emptyDirectoryCount > 0)
  )
  const willPruneEmptyDirs = Boolean(
    orphanScan && pruneEmptyDirectories && orphanScan.emptyDirectoryCount > 0
  )
  const canRunOrphanCleanup = selectedOrphanSummary.count > 0 || willPruneEmptyDirs

  async function confirmOrphanCleanup() {
    if (orphanCleaning || !canRunOrphanCleanup) return
    setOrphanCleaning(true)
    try {
      const payload: OrphanArtifactCleanupRequest = {
        categories: Array.from(selectedOrphanCategories),
        relativePaths: [],
        pruneEmptyDirectories
      }
      const { data } = await apiClient.post<OrphanArtifactCleanupResult>(
        '/recovery/orphan-artifacts/cleanup',
        payload
      )
      setOrphanCleanupConfirmOpen(false)

      const summaryParts: string[] = []
      if (data.deletedFileCount > 0) {
        summaryParts.push(
          `已清理 ${data.deletedFileCount} 个文件（释放 ${formatFileSize(data.freedBytes)}）`
        )
      }
      if (data.deletedDirectoryCount > 0) {
        summaryParts.push(`移除 ${data.deletedDirectoryCount} 个空目录`)
      }
      if (summaryParts.length > 0) {
        toast.success(summaryParts.join('，'))
      } else {
        toast.info('未删除任何文件或目录')
      }

      if (data.warnings.length > 0) {
        toast.warning(
          data.warnings.length === 1
            ? data.warnings[0]
            : `${data.warnings[0]}（共 ${data.warnings.length} 条提示）`
        )
      }

      await scanOrphanArtifacts()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '清理磁盘残余失败，请稍后重试'))
    } finally {
      setOrphanCleaning(false)
    }
  }

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='恢复中心'
        actions={
          <>
            {finalizationsCount > 0 && (
              <Button variant='outline' asChild>
                <Link to='/transcode-tasks'>
                  中断转码 ({finalizationsCount})
                  <ArrowUpRight className='size-4' />
                </Link>
              </Button>
            )}
            <Button
              variant='outline'
              disabled={loading || recordingFailureLoading}
              onClick={() => void refreshAll()}
            >
              <RefreshCw
                className={loading || recordingFailureLoading ? 'animate-spin' : 'size-4'}
              />
              刷新
            </Button>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void refreshAll()}
          retrying={loading || recordingFailureLoading}
        />
      )}

      <Tabs defaultValue='failures' className='space-y-4'>
        <TabsList className='h-auto w-full flex-wrap justify-start gap-1 p-1 sm:w-auto'>
          <TabsTrigger value='failures' className='gap-2'>
            录制失败产物
            <Badge variant='secondary' className='px-1.5'>
              {recordingFailureTotal}
            </Badge>
          </TabsTrigger>
          <TabsTrigger value='live-rooms' className='gap-2'>
            重试开录
            <Badge variant='secondary' className='px-1.5'>
              {liveRooms.length}
            </Badge>
          </TabsTrigger>
        </TabsList>

        <TabsContent value='failures'>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-col gap-3 border-b px-5 py-3.5 sm:flex-row sm:items-center sm:justify-between'>
              <div className='flex flex-wrap items-center gap-2'>
                <Select value={recordingFailureKind} onValueChange={handleRecordingFailureFilter}>
                  <SelectTrigger className='w-[168px]' aria-label='录制失败原因筛选'>
                    <SelectValue placeholder='全部原因' />
                  </SelectTrigger>
                  <SelectContent>
                    {RECORDING_FAILURE_KINDS.map((option) => (
                      <SelectItem key={option.value} value={option.value}>
                        {option.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
                <span className='text-xs text-muted-foreground tabular-nums'>
                  共 {recordingFailureTotal} 条
                </span>
              </div>
            </div>

            {recordingFailureLoading && recordingFailures.length === 0 ? (
              <div className='space-y-2 p-4'>
                {Array.from({ length: 5 }).map((_, index) => (
                  <Skeleton key={index} className='h-14 w-full rounded-lg' />
                ))}
              </div>
            ) : !recordingFailureLoading && recordingFailures.length === 0 ? (
              <div className='p-4'>
                <EmptyState
                  title='没有匹配的录制失败产物'
                  actionText={recordingFailureKind !== 'all' ? '清除筛选' : undefined}
                  onAction={
                    recordingFailureKind !== 'all'
                      ? () => handleRecordingFailureFilter('all')
                      : undefined
                  }
                />
              </div>
            ) : isMobile ? (
              <div className='grid min-w-0 gap-3 p-3 sm:p-4'>
                {recordingFailures.map((row) => (
                  <article
                    key={row.recordTaskId}
                    className='failure-card grid min-w-0 gap-3 overflow-hidden rounded-xl border bg-card p-3.5 sm:p-4'
                  >
                    <div className='flex min-w-0 items-start justify-between gap-3'>
                      <div className='min-w-0'>
                        <Link
                          to='/record-tasks/$id'
                          params={{ id: row.recordTaskId }}
                          className='text-sm font-semibold break-words hover:text-primary hover:underline'
                        >
                          {row.liveRoomTitle}
                        </Link>
                        <div className='mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                          <PlatformMark name={row.platformName} /> · 分片 #{row.segmentIndex}
                        </div>
                      </div>
                      <StatusBadge
                        size='sm'
                        label={row.failureLabel}
                        status={failureBadgeStatus(row)}
                      />
                    </div>

                    <p className='m-0 text-xs leading-relaxed break-words text-muted-foreground'>
                      {row.recommendedAction}
                    </p>
                    <div className='grid min-w-0 grid-cols-2 gap-2.5 overflow-hidden rounded-lg bg-muted/40 p-3 text-xs'>
                      <div className='min-w-0'>
                        <div className='text-xs text-muted-foreground'>媒体状态</div>
                        <div className='mt-0.5'>
                          {row.fileExists ? '本地文件存在' : '本地文件缺失'}
                        </div>
                      </div>
                      <div className='min-w-0'>
                        <div className='text-xs text-muted-foreground'>时长 / 大小</div>
                        <div className='mt-0.5 tabular-nums'>
                          {formatDurationSeconds(row.durationSeconds)} · {formatFileSize(row.fileSizeBytes)}
                        </div>
                      </div>
                      {row.filePath && (
                        <div className='col-span-2 min-w-0'>
                          <div className='text-xs text-muted-foreground'>文件</div>
                          <div className='mt-0.5 font-mono text-xs break-all text-muted-foreground'>
                            {row.filePath}
                          </div>
                        </div>
                      )}
                      {row.errorMessage && (
                        <div className='col-span-2 min-w-0'>
                          <div className='text-xs text-muted-foreground'>原始错误</div>
                          <div className='mt-0.5 text-xs break-words text-destructive'>
                            {row.errorMessage}
                          </div>
                        </div>
                      )}
                    </div>

                    <div className='flex flex-wrap items-center gap-2 border-t pt-2.5'>
                      {row.canAccept && (
                        <Button
                          size='sm'
                          className='flex-1'
                          disabled={pendingKeys.has(`accept:${row.recordTaskId}`)}
                          onClick={() => handleAcceptClick(row)}
                        >
                          {pendingKeys.has(`accept:${row.recordTaskId}`) && (
                            <Loader2 className='size-3.5 animate-spin' />
                          )}
                          确认有效
                        </Button>
                      )}
                      {row.canRepair && (
                        <Button
                          size='sm'
                          variant='outline'
                          className='flex-1'
                          disabled={pendingKeys.has(`repair:${row.recordTaskId}`)}
                          onClick={() => void repairRecordingArtifact(row)}
                        >
                          {pendingKeys.has(`repair:${row.recordTaskId}`) && (
                            <Loader2 className='size-3.5 animate-spin' />
                          )}
                          修复
                        </Button>
                      )}
                      {row.canRetryRoom && (
                        <Button
                          size='sm'
                          variant='outline'
                          className='flex-1'
                          disabled={pendingKeys.has(`retry:${row.liveRoomId}`)}
                          onClick={() => void retryLiveRoom(row.liveRoomId)}
                        >
                          {pendingKeys.has(`retry:${row.liveRoomId}`) && (
                            <Loader2 className='size-3.5 animate-spin' />
                          )}
                          重试开录
                        </Button>
                      )}
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              <div className='overflow-x-auto'>
                <Table className='min-w-[1020px]'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='min-w-[190px] ps-4'>直播间 / 分片</TableHead>
                      <TableHead className='min-w-[260px]'>原因与建议</TableHead>
                      <TableHead className='min-w-[250px]'>本地产物</TableHead>
                      <TableHead className='w-[250px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {recordingFailures.map((row) => (
                      <TableRow key={row.recordTaskId} className='align-top'>
                        <TableCell className='ps-4'>
                          <Link
                            to='/record-tasks/$id'
                            params={{ id: row.recordTaskId }}
                            className='text-sm font-medium hover:text-primary hover:underline'
                          >
                            {row.liveRoomTitle}
                          </Link>
                          <div className='mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                            <PlatformMark name={row.platformName} /> · 分片 #{row.segmentIndex}
                          </div>
                          <div className='mt-0.5 font-mono text-xs text-muted-foreground'>
                            {row.roomId}
                          </div>
                        </TableCell>
                        <TableCell>
                          <StatusBadge
                            size='sm'
                            label={row.failureLabel}
                            status={failureBadgeStatus(row)}
                          />
                          <div className='mt-1.5 text-xs leading-relaxed text-muted-foreground'>
                            {row.recommendedAction}
                          </div>
                          {row.errorMessage && (
                            <div className='mt-1.5 line-clamp-2 text-xs leading-relaxed text-destructive'>
                              {row.errorMessage}
                            </div>
                          )}
                        </TableCell>
                        <TableCell>
                          <div className='max-w-[280px] truncate font-mono text-xs text-muted-foreground' title={row.filePath || ''}>
                            {row.filePath || '--'}
                          </div>
                          <div className='mt-1 text-xs text-muted-foreground tabular-nums'>
                            {formatDurationSeconds(row.durationSeconds)} · {formatFileSize(row.fileSizeBytes)}
                          </div>
                        </TableCell>
                        <TableCell className='pe-4 whitespace-nowrap'>
                          <div className='flex flex-wrap items-center justify-end gap-1.5'>
                            {row.canAccept && (
                              <Button
                                size='sm'
                                disabled={pendingKeys.has(`accept:${row.recordTaskId}`)}
                                onClick={() => handleAcceptClick(row)}
                              >
                                {pendingKeys.has(`accept:${row.recordTaskId}`) && (
                                  <Loader2 className='size-3.5 animate-spin' />
                                )}
                                确认有效
                              </Button>
                            )}
                            {row.canRepair && (
                              <Button
                                size='sm'
                                variant='outline'
                                disabled={pendingKeys.has(`repair:${row.recordTaskId}`)}
                                onClick={() => void repairRecordingArtifact(row)}
                              >
                                {pendingKeys.has(`repair:${row.recordTaskId}`) && (
                                  <Loader2 className='size-3.5 animate-spin' />
                                )}
                                修复
                              </Button>
                            )}
                            {row.canRetryRoom && (
                              <Button
                                size='sm'
                                variant='outline'
                                disabled={pendingKeys.has(`retry:${row.liveRoomId}`)}
                                onClick={() => void retryLiveRoom(row.liveRoomId)}
                              >
                                {pendingKeys.has(`retry:${row.liveRoomId}`) && (
                                  <Loader2 className='size-3.5 animate-spin' />
                                )}
                                重试开录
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

            {recordingFailureTotal > recordingFailurePageSize && (
              <div className='border-t px-4 py-3'>
                <PaginationBar
                  page={recordingFailurePage}
                  totalPages={Math.max(1, Math.ceil(recordingFailureTotal / recordingFailurePageSize))}
                  onPageChange={handleRecordingFailurePage}
                />
              </div>
            )}
          </Card>
        </TabsContent>

        <TabsContent value='live-rooms'>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-wrap items-center justify-between gap-3 border-b px-5 py-3.5'>
              <span className='text-xs text-muted-foreground tabular-nums'>
                共 {liveRooms.length} 个待重试直播间
              </span>
              <HintTooltip content={liveRooms.length === 0 ? '当前没有待重试的直播间' : undefined}>
                <Button
                  disabled={retryAllLoading || liveRooms.length === 0}
                  onClick={() => setRetryAllConfirmOpen(true)}
                >
                  {retryAllLoading ? (
                    <Loader2 className='size-4 animate-spin' />
                  ) : (
                    <RotateCcw className='size-4' />
                  )}
                  重试全部直播间
                </Button>
              </HintTooltip>
            </div>
            {loading && !overview ? (
              <div className='space-y-2 p-4'>
                {Array.from({ length: 4 }).map((_, index) => (
                  <Skeleton key={index} className='h-14 w-full rounded-lg' />
                ))}
              </div>
            ) : !loading && liveRooms.length === 0 ? (
              <div className='p-4'>
                <EmptyState title='暂无可重试的直播间' />
              </div>
            ) : isMobile ? (
              <div className='grid min-w-0 gap-3 p-3 sm:p-4'>
                {liveRooms.map((row) => (
                  <article
                    key={row.liveRoomId}
                    className='grid min-w-0 gap-3 overflow-hidden rounded-xl border bg-card p-3.5 sm:p-4'
                  >
                    <div className='flex min-w-0 items-start justify-between gap-3'>
                      <div className='min-w-0'>
                        <Link
                          to='/live-rooms'
                          search={{ q: liveRoomTitle(row) }}
                          className='text-sm font-semibold break-words hover:text-primary hover:underline'
                        >
                          {liveRoomTitle(row)}
                        </Link>
                        <div className='mt-0.5 text-xs text-muted-foreground'>
                          {row.anchorName || '未知主播'} · {row.roomId}
                        </div>
                      </div>
                      <PlatformMark name={row.platformName} />
                    </div>

                    <div className='flex flex-wrap items-center gap-2'>
                      <StatusBadge
                        size='sm'
                        label={autoStartDecisionLabel(row.lastAutoStartDecisionCode)}
                        status={autoStartDecisionStatus(row.lastAutoStartDecisionCode)}
                      />
                      <span className='text-xs text-muted-foreground'>
                        {formatDate(row.lastAutoStartDecisionAt)}
                      </span>
                    </div>

                    <div className='min-w-0 overflow-hidden rounded-lg bg-muted/40 p-3 text-xs'>
                      <div className='text-xs text-muted-foreground'>最近决策</div>
                      <div className='mt-0.5 break-words'>{autoStartDecisionSummary(row)}</div>
                      {row.lastAutoStartDecisionDetail && (
                        <div className='mt-1.5 text-xs leading-relaxed break-words text-muted-foreground'>
                          {row.lastAutoStartDecisionDetail}
                        </div>
                      )}
                    </div>

                    <div className='border-t pt-2.5'>
                      <Button
                        size='sm'
                        className='w-full'
                        disabled={pendingKeys.has(`retry:${row.liveRoomId}`)}
                        onClick={() => void retryLiveRoom(row.liveRoomId)}
                      >
                        {pendingKeys.has(`retry:${row.liveRoomId}`) && (
                          <Loader2 className='size-3.5 animate-spin' />
                        )}
                        重试开录
                      </Button>
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              <div className='overflow-x-auto'>
                <Table className='min-w-[920px]'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='min-w-[220px] ps-4'>直播间</TableHead>
                      <TableHead className='w-[110px]'>平台</TableHead>
                      <TableHead className='min-w-[320px]'>最近决策</TableHead>
                      <TableHead className='w-[160px]'>最近巡检</TableHead>
                      <TableHead className='w-[120px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {liveRooms.map((row) => (
                      <TableRow key={row.liveRoomId} className='align-top'>
                        <TableCell className='ps-4'>
                          <Link
                            to='/live-rooms'
                            search={{ q: liveRoomTitle(row) }}
                            className='text-sm font-medium hover:text-primary hover:underline'
                          >
                            {liveRoomTitle(row)}
                          </Link>
                          <div className='mt-0.5 text-xs text-muted-foreground'>
                            {row.anchorName || '未知主播'} · <span className='font-mono'>{row.roomId}</span>
                          </div>
                        </TableCell>
                        <TableCell className='whitespace-nowrap'>
                          <PlatformMark name={row.platformName} />
                        </TableCell>
                        <TableCell>
                          <div className='flex flex-wrap items-center gap-2'>
                            <StatusBadge
                              size='sm'
                              label={autoStartDecisionLabel(row.lastAutoStartDecisionCode)}
                              status={autoStartDecisionStatus(row.lastAutoStartDecisionCode)}
                            />
                            <span className='text-xs text-muted-foreground'>
                              {formatDate(row.lastAutoStartDecisionAt)}
                            </span>
                          </div>
                          <div className='mt-1.5 text-xs leading-relaxed text-muted-foreground'>
                            {autoStartDecisionSummary(row)}
                          </div>
                          {row.lastAutoStartDecisionDetail && (
                            <div className='mt-1 max-w-md text-xs leading-relaxed break-words whitespace-pre-wrap text-muted-foreground/80'>
                              {row.lastAutoStartDecisionDetail}
                            </div>
                          )}
                        </TableCell>
                        <TableCell className='text-xs whitespace-nowrap text-muted-foreground tabular-nums'>
                          {formatDate(row.lastCheckedAt)}
                        </TableCell>
                        <TableCell className='pe-4 text-right whitespace-nowrap'>
                          <Button
                            size='sm'
                            variant='outline'
                            disabled={pendingKeys.has(`retry:${row.liveRoomId}`)}
                            onClick={() => void retryLiveRoom(row.liveRoomId)}
                          >
                            {pendingKeys.has(`retry:${row.liveRoomId}`) && (
                              <Loader2 className='size-3.5 animate-spin' />
                            )}
                            重试开录
                          </Button>
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </div>
            )}
          </Card>
        </TabsContent>
      </Tabs>

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex flex-wrap items-center justify-between gap-2 px-4 py-3.5 sm:px-5'>
          <div className='flex min-w-0 flex-wrap items-center gap-2'>
            <HardDrive className='size-4 shrink-0 text-muted-foreground' />
            <span className='text-sm font-semibold'>磁盘残余清理</span>
            {orphanScan && (
              <Badge variant='secondary' className='px-1.5 tabular-nums'>
                {orphanScan.totalFileCount} 项 · {formatFileSize(orphanScan.totalBytes)}
              </Badge>
            )}
            {orphanScan && orphanScan.emptyDirectoryCount > 0 && (
              <Badge variant='outline' className='px-1.5 tabular-nums'>
                空目录 {orphanScan.emptyDirectoryCount}
              </Badge>
            )}
          </div>
          <div className='flex flex-wrap items-center gap-2'>
            <Button
              size='sm'
              variant='outline'
              disabled={orphanScanning || orphanCleaning}
              onClick={() => void scanOrphanArtifacts()}
            >
              {orphanScanning ? (
                <Loader2 className='size-3.5 animate-spin' />
              ) : (
                <Search className='size-3.5' />
              )}
              扫描残余
            </Button>
            {hasOrphanFindings && (
              <Button
                size='sm'
                variant='destructive'
                disabled={orphanCleaning || orphanScanning || !canRunOrphanCleanup}
                onClick={() => setOrphanCleanupConfirmOpen(true)}
              >
                {orphanCleaning ? (
                  <Loader2 className='size-3.5 animate-spin' />
                ) : (
                  <Trash2 className='size-3.5' />
                )}
                清理选中
              </Button>
            )}
          </div>
        </div>

        {orphanScanning && !orphanScan ? (
          <div className='space-y-2 border-t p-4'>
            {Array.from({ length: 3 }).map((_, index) => (
              <Skeleton key={index} className='h-10 w-full rounded-lg' />
            ))}
          </div>
        ) : orphanScan ? (
          !hasOrphanFindings ? (
            <div className='border-t px-5 py-6 text-center text-xs text-muted-foreground'>
              未发现可清理的磁盘残余
            </div>
          ) : (
            <div className='border-t'>
              <div className='grid min-w-0 grid-cols-1 gap-2 p-4 sm:grid-cols-2 lg:grid-cols-3'>
                {ORPHAN_CATEGORY_OPTIONS.map((option) => {
                  const stat = orphanCategoryStats.get(option.key)
                  const count = stat?.count ?? 0
                  const bytes = stat?.totalBytes ?? 0
                  const checked = selectedOrphanCategories.has(option.key)
                  return (
                    <label
                      key={option.key}
                      className={cn(
                        'flex min-w-0 cursor-pointer items-center justify-between gap-2 rounded-lg border px-3 py-2 text-xs transition-colors hover:bg-muted/40',
                        checked && 'border-primary/40 bg-primary/5'
                      )}
                    >
                      <span className='flex min-w-0 items-center gap-2'>
                        <Checkbox
                          checked={checked}
                          onCheckedChange={(value) =>
                            toggleOrphanCategory(option.key, value === true)
                          }
                        />
                        <span className='truncate font-medium'>{option.label}</span>
                      </span>
                      <span className='shrink-0 text-muted-foreground tabular-nums'>
                        {count} · {formatFileSize(bytes)}
                      </span>
                    </label>
                  )
                })}
                <label
                  className={cn(
                    'flex min-w-0 cursor-pointer items-center justify-between gap-2 rounded-lg border px-3 py-2 text-xs transition-colors hover:bg-muted/40',
                    pruneEmptyDirectories && 'border-primary/40 bg-primary/5'
                  )}
                >
                  <span className='flex min-w-0 items-center gap-2'>
                    <Checkbox
                      checked={pruneEmptyDirectories}
                      onCheckedChange={(value) => setPruneEmptyDirectories(value === true)}
                    />
                    <span className='truncate font-medium'>空目录</span>
                  </span>
                  <span className='shrink-0 text-muted-foreground tabular-nums'>
                    {orphanScan.emptyDirectoryCount} 个
                  </span>
                </label>
              </div>

              {orphanScan.items.length > 0 && (
                <div className='border-t'>
                  <div className='max-h-64 overflow-y-auto'>
                    {isMobile ? (
                      <div className='divide-y'>
                        {orphanScan.items.map((item) => (
                          <div key={item.relativePath} className='min-w-0 space-y-1 px-4 py-2.5'>
                            <div className='font-mono text-xs break-all text-foreground'>
                              {item.relativePath}
                            </div>
                            <div className='flex flex-wrap items-center justify-between gap-2 text-xs'>
                              <Badge variant='secondary' className='px-1.5 font-normal'>
                                {ORPHAN_CATEGORY_LABEL_MAP[item.category] ?? item.category}
                              </Badge>
                              <span className='text-muted-foreground tabular-nums'>
                                {formatFileSize(item.sizeBytes)}
                              </span>
                            </div>
                          </div>
                        ))}
                      </div>
                    ) : (
                      <Table className='w-full table-fixed'>
                        <TableHeader>
                          <TableRow className='bg-muted/30 hover:bg-muted/30'>
                            <TableHead className='ps-5'>文件路径</TableHead>
                            <TableHead className='w-[156px]'>分类</TableHead>
                            <TableHead className='w-[108px] pe-5 text-right'>大小</TableHead>
                          </TableRow>
                        </TableHeader>
                        <TableBody>
                          {orphanScan.items.map((item) => (
                            <TableRow key={item.relativePath}>
                              <TableCell className='ps-5 font-mono text-xs break-all text-muted-foreground'>
                                {item.relativePath}
                              </TableCell>
                              <TableCell className='whitespace-nowrap'>
                                <Badge variant='secondary' className='px-1.5 font-normal'>
                                  {ORPHAN_CATEGORY_LABEL_MAP[item.category] ?? item.category}
                                </Badge>
                              </TableCell>
                              <TableCell className='pe-5 text-right text-xs whitespace-nowrap text-muted-foreground tabular-nums'>
                                {formatFileSize(item.sizeBytes)}
                              </TableCell>
                            </TableRow>
                          ))}
                        </TableBody>
                      </Table>
                    )}
                  </div>
                  {orphanScan.truncated && (
                    <div className='border-t px-4 py-2 text-xs text-muted-foreground tabular-nums sm:px-5'>
                      仅预览前 {orphanScan.items.length} 项，清理将按选中分类处理全部匹配文件
                    </div>
                  )}
                </div>
              )}
            </div>
          )
        ) : null}
      </Card>

      {mergedArtifacts.length > 0 && (
        <Collapsible open={mergedOpen} onOpenChange={setMergedOpen}>
          <Card className='gap-0 overflow-hidden py-0'>
            <CollapsibleTrigger asChild>
              <button
                type='button'
                className='flex w-full items-center justify-between gap-3 px-5 py-3.5 text-left transition-colors hover:bg-muted/30'
              >
                <div className='flex items-center gap-2'>
                  <span className='text-sm font-semibold'>短分片合并历史</span>
                  <Badge variant='secondary' className='px-1.5'>
                    {mergedArtifacts.length}
                  </Badge>
                </div>
                <ChevronDown
                  className={cn(
                    'size-4 text-muted-foreground transition-transform',
                    mergedOpen && 'rotate-180'
                  )}
                />
              </button>
            </CollapsibleTrigger>
            <CollapsibleContent>
              <div className='border-t'>
                <div className='overflow-x-auto'>
                  <Table className='min-w-[820px]'>
                    <TableHeader>
                      <TableRow className='bg-muted/30 hover:bg-muted/30'>
                        <TableHead className='min-w-[180px] ps-4'>源分片</TableHead>
                        <TableHead className='w-[110px]'>状态</TableHead>
                        <TableHead className='min-w-[260px]'>合并结果</TableHead>
                        <TableHead className='min-w-[260px] pe-4'>恢复目录</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {mergedArtifacts.map((row) => (
                        <TableRow key={row.sourceRecordTaskId} className='align-top'>
                          <TableCell className='ps-4'>
                            <Link
                              to='/record-tasks/$id'
                              params={{ id: row.sourceRecordTaskId }}
                              className='font-mono text-xs font-semibold text-primary hover:underline'
                            >
                              {row.sourceRecordTaskId.slice(0, 8)}
                            </Link>
                            <div className='mt-1 text-xs text-muted-foreground tabular-nums'>
                              {formatDurationSeconds(row.sourceDurationSeconds)} · {formatDate(row.createdAt)}
                            </div>
                          </TableCell>
                          <TableCell>
                            <StatusBadge
                              size='sm'
                              label={row.mergedIntoRecordTaskId ? '已合并' : '仅恢复保留'}
                              status='completed'
                            />
                          </TableCell>
                          <TableCell className='font-mono text-xs break-all text-muted-foreground'>
                            {row.mergedIntoRecordTaskId ? (
                              <Link
                                to='/record-tasks/$id'
                                params={{ id: row.mergedIntoRecordTaskId }}
                                className='text-primary hover:underline'
                              >
                                {row.mergedVideoPath || row.mergedIntoRecordTaskId}
                              </Link>
                            ) : (
                              row.mergedVideoPath || '未生成独立结果'
                            )}
                          </TableCell>
                          <TableCell className='pe-4 font-mono text-xs break-all text-muted-foreground'>
                            {row.recoveryDirectory || '--'}
                          </TableCell>
                        </TableRow>
                      ))}
                    </TableBody>
                  </Table>
                </div>
              </div>
            </CollapsibleContent>
          </Card>
        </Collapsible>
      )}

      <ConfirmDialog
        open={!!pendingAccept}
        onOpenChange={(open) => {
          if (!open && !(pendingAccept && pendingKeys.has(`accept:${pendingAccept.recordTaskId}`))) {
            setPendingAccept(null)
          }
        }}
        title='确认认领短分片'
        desc={
          pendingAccept
            ? `该分片时长仅 ${formatDurationSeconds(pendingAccept.durationSeconds)}。确认后它将转为待上传状态，不会自动触发上传。`
            : ''
        }
        confirmText='确认认领'
        cancelBtnText='取消'
        isLoading={
          pendingAccept ? pendingKeys.has(`accept:${pendingAccept.recordTaskId}`) : false
        }
        handleConfirm={() => {
          if (pendingAccept) {
            void acceptRecordingArtifact(pendingAccept, true)
          }
        }}
      />

      <ConfirmDialog
        open={retryAllConfirmOpen}
        onOpenChange={(open) => !retryAllLoading && setRetryAllConfirmOpen(open)}
        title='重试全部直播间'
        desc={`确认对当前 ${liveRooms.length} 个异常直播间批量重新检测并尝试开录吗？`}
        confirmText='开始重试'
        cancelBtnText='取消'
        isLoading={retryAllLoading}
        handleConfirm={() => void retryAllLiveRooms()}
        className='sm:max-w-md'
      />

      <ConfirmDialog
        open={orphanCleanupConfirmOpen}
        onOpenChange={(open) => !orphanCleaning && setOrphanCleanupConfirmOpen(open)}
        title='确认清理磁盘残余'
        desc={
          selectedOrphanSummary.count > 0 && willPruneEmptyDirs
            ? `将删除 ${selectedOrphanSummary.count} 个文件（约 ${formatFileSize(selectedOrphanSummary.bytes)}）并移除空目录，操作不可撤销。`
            : selectedOrphanSummary.count > 0
              ? `将删除 ${selectedOrphanSummary.count} 个文件（约 ${formatFileSize(selectedOrphanSummary.bytes)}），操作不可撤销。`
              : `将移除 ${orphanScan?.emptyDirectoryCount ?? 0} 个空目录。`
        }
        confirmText='确认清理'
        cancelBtnText='取消'
        destructive
        isLoading={orphanCleaning}
        handleConfirm={() => void confirmOrphanCleanup()}
        className='sm:max-w-md'
      />
    </Main>
  )
}
