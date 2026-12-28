import { useCallback, useEffect, useState } from 'react'
import axios from 'axios'
import { toast } from 'sonner'
import { AlertCircle, RefreshCw } from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useViewport } from '@/hooks/use-viewport'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { StatusBadge } from '@/components/status-badge'
import { PaginationBar } from '@/components/pagination-bar'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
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
  RecoverableFinalization,
  RecoverableLiveRoom,
  RecordingFailureItem,
  RecordingFailureListResponse,
  RecoveryActionResult,
  RecoveryOverview
} from '@/types'
import {
  autoStartDecisionLabelMap,
  formatAutoStartDecisionSummary,
  taskStatusLabelMap
} from '@/types'
import { formatDate } from '@/lib/format'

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

function formatBytes(bytes?: number) {
  if (typeof bytes !== 'number' || !Number.isFinite(bytes) || bytes < 0) {
    return '-'
  }

  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let index = 0
  let value = bytes
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index += 1
  }

  return `${value.toFixed(value >= 100 || index === 0 ? 0 : value >= 10 ? 1 : 2)} ${units[index]}`
}

function formatDuration(seconds?: number) {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds)) {
    return '未知时长'
  }
  return seconds < 60
    ? `${seconds.toFixed(seconds < 10 ? 1 : 0)} 秒`
    : `${(seconds / 60).toFixed(1)} 分钟`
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

function finalizationTitle(item: RecoverableFinalization) {
  return item.liveRoomTitle || item.roomId
}

export function RecoveryPage() {
  const { submitJob } = useJobSubmission()
  const { isMobile } = useViewport()

  const [loading, setLoading] = useState(false)
  const [retryAllLoading, setRetryAllLoading] = useState(false)
  const [resumeAllLoading, setResumeAllLoading] = useState(false)
  const [runningKey, setRunningKey] = useState('')
  const [loadError, setLoadError] = useState('')
  const [overview, setOverview] = useState<RecoveryOverview | null>(null)
  const [recordingFailures, setRecordingFailures] = useState<RecordingFailureItem[]>([])
  const [recordingFailureTotal, setRecordingFailureTotal] = useState(0)
  const [recordingFailurePage, setRecordingFailurePage] = useState(1)
  const [recordingFailureKind, setRecordingFailureKind] = useState('all')
  const [recordingFailureLoading, setRecordingFailureLoading] = useState(false)
  const [pendingAccept, setPendingAccept] = useState<RecordingFailureItem | null>(null)

  const liveRooms = overview?.liveRooms ?? []
  const finalizations = overview?.finalizations ?? []
  const mergedArtifacts = overview?.mergedArtifacts ?? []
  const recordingFailurePageSize = isMobile ? 8 : 20

  const loadOverview = useCallback(async () => {
    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<RecoveryOverview>('/recovery')
      setOverview(data)
    } catch (error) {
      setLoadError(
        axios.isAxiosError(error) && error.response?.status === 404
          ? '当前后端还没有部署恢复中心接口。请先同步更新并重启后端，再打开这个页面。'
          : getApiErrorMessage(error, '恢复中心加载失败，请稍后重试。')
      )
    } finally {
      setLoading(false)
    }
  }, [])

  const loadRecordingFailures = useCallback(
    async (page = recordingFailurePage, kind = recordingFailureKind) => {
      setRecordingFailureLoading(true)
      try {
        const { data } = await apiClient.get<RecordingFailureListResponse>(
          '/recovery/recording-failures',
          {
            params: {
              failureKind: kind !== 'all' ? kind : undefined,
              skip: (page - 1) * recordingFailurePageSize,
              take: recordingFailurePageSize
            }
          }
        )
        setRecordingFailures(data.items)
        setRecordingFailureTotal(data.totalCount)
      } catch (error) {
        toast.error(getApiErrorMessage(error, '录制失败产物加载失败。'))
      } finally {
        setRecordingFailureLoading(false)
      }
    },
    [recordingFailureKind, recordingFailurePage, recordingFailurePageSize]
  )

  useEffect(() => {
    void Promise.all([loadOverview(), loadRecordingFailures(1, 'all')])
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  function showActionResult(result: RecoveryActionResult) {
    const summary = result.messages[0] ?? `成功 ${result.successCount}，失败 ${result.failedCount}`

    if (result.failedCount > 0 && result.successCount === 0) {
      toast.warning(summary)
      return
    }

    if (result.failedCount > 0) {
      toast.warning(`成功 ${result.successCount} 项，失败 ${result.failedCount} 项`)
      return
    }

    toast.success(summary)
  }

  async function acceptRecordingArtifact(item: RecordingFailureItem, confirmShortArtifact: boolean) {
    setRunningKey(`accept:${item.recordTaskId}`)
    try {
      const { data } = await apiClient.post<RecoveryActionResult>(
        `/recovery/recording-failures/${item.recordTaskId}/accept`,
        { confirmShortArtifact }
      )
      showActionResult(data)
      await Promise.all([loadOverview(), loadRecordingFailures()])
    } catch (error) {
      toast.error(getApiErrorMessage(error, '分片校验未通过。'))
    } finally {
      setRunningKey('')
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
    setRunningKey(`repair:${item.recordTaskId}`)
    try {
      await submitJob(`/recovery/recording-failures/${item.recordTaskId}/repair`, undefined, {
        successMessage: '非破坏修复已提交到后台，可在进度卡片中取消。',
        onSettled: () => {
          void loadRecordingFailures()
        }
      })
    } finally {
      setRunningKey('')
    }
  }

  async function retryLiveRoom(liveRoomId: string) {
    setRunningKey(`retry:${liveRoomId}`)

    try {
      const { data } = await apiClient.post<RecoveryActionResult>(
        `/recovery/live-rooms/${liveRoomId}/retry`
      )
      showActionResult(data)
      await loadOverview()
    } catch (error) {
      toast.error(getApiErrorMessage(error, '重试开录失败，请稍后重试。'))
    } finally {
      setRunningKey('')
    }
  }

  async function retryAllLiveRooms() {
    setRetryAllLoading(true)

    try {
      await submitJob('/recovery/live-rooms/retry-all', undefined, {
        successMessage: '批量重试开录已提交到后台，可在进度卡片中查看或取消。',
        onSettled: () => {
          void loadOverview()
        }
      })
    } finally {
      setRetryAllLoading(false)
    }
  }

  async function resumeFinalization(recordTaskId: string) {
    setRunningKey(`resume:${recordTaskId}`)

    try {
      await submitJob(`/recovery/finalizations/${recordTaskId}/resume`, undefined, {
        successMessage: '恢复转码已提交到后台。',
        onSettled: () => {
          void loadOverview()
        }
      })
    } finally {
      setRunningKey('')
    }
  }

  async function resumeAllFinalizations() {
    setResumeAllLoading(true)

    try {
      await submitJob('/recovery/finalizations/resume-all', undefined, {
        successMessage: '批量恢复转码已提交到后台，可在进度卡片中查看或取消。',
        onSettled: () => {
          void loadOverview()
        }
      })
    } finally {
      setResumeAllLoading(false)
    }
  }

  function handleRecordingFailureFilter(value: string) {
    setRecordingFailureKind(value)
    setRecordingFailurePage(1)
    void loadRecordingFailures(1, value)
  }

  function handleRecordingFailurePage(page: number) {
    setRecordingFailurePage(page)
    void loadRecordingFailures(page, recordingFailureKind)
  }

  async function refreshAll() {
    await Promise.all([
      loadOverview(),
      loadRecordingFailures(recordingFailurePage, recordingFailureKind)
    ])
  }

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='恢复中心'
        actions={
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
        }
      />

      {loadError && (
        <Alert variant='destructive'>
          <AlertCircle className='size-4' />
          <AlertTitle>加载失败</AlertTitle>
          <AlertDescription>{loadError}</AlertDescription>
        </Alert>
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
          <TabsTrigger value='finalizations' className='gap-2'>
            恢复转码
            <Badge variant='secondary' className='px-1.5'>
              {finalizations.length}
            </Badge>
          </TabsTrigger>
          <TabsTrigger value='merged' className='gap-2'>
            合并记录
            <Badge variant='secondary' className='px-1.5'>
              {mergedArtifacts.length}
            </Badge>
          </TabsTrigger>
        </TabsList>

        <TabsContent value='failures'>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-col gap-3 border-b px-5 py-4 sm:flex-row sm:items-center sm:justify-between'>
              <div className='flex items-center gap-2'>
                <h2 className='text-sm font-semibold'>录制失败产物</h2>
                <span className='text-xs text-muted-foreground'>共 {recordingFailureTotal} 条</span>
              </div>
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
              </div>
            </div>

            {!recordingFailureLoading && recordingFailures.length === 0 ? (
              <div className='p-4'>
                <EmptyState title='没有匹配的录制失败产物' />
              </div>
            ) : isMobile ? (
              <div className='grid gap-3 p-4'>
                {recordingFailures.map((row) => (
                  <article
                    key={row.recordTaskId}
                    className='failure-card grid gap-3 rounded-xl border bg-card p-4'
                  >
                    <div className='flex items-start justify-between gap-3'>
                      <div className='min-w-0'>
                        <div className='text-sm font-semibold'>{row.liveRoomTitle}</div>
                        <div className='mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                          <PlatformMark name={row.platformName} /> · 分片 #{row.segmentIndex}
                        </div>
                      </div>
                      <StatusBadge
                        size='sm'
                        label={row.failureLabel}
                        status={row.isRepairing ? 'processing' : 'warn'}
                      />
                    </div>

                    <p className='m-0 text-xs leading-relaxed text-muted-foreground'>
                      {row.recommendedAction}
                    </p>
                    <div className='grid grid-cols-2 gap-2.5 rounded-lg bg-muted/40 p-3 text-xs'>
                      <div className='min-w-0'>
                        <div className='text-xs text-muted-foreground'>媒体状态</div>
                        <div className='mt-0.5'>
                          {row.fileExists ? '本地文件存在' : '本地文件缺失'}
                        </div>
                      </div>
                      <div className='min-w-0'>
                        <div className='text-xs text-muted-foreground'>时长 / 大小</div>
                        <div className='mt-0.5'>
                          {formatDuration(row.durationSeconds)} · {formatBytes(row.fileSizeBytes)}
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

                    <div className='flex flex-wrap items-center gap-2'>
                      {row.canAccept && (
                        <Button
                          size='sm'
                          disabled={runningKey === `accept:${row.recordTaskId}`}
                          onClick={() => handleAcceptClick(row)}
                        >
                          确认有效
                        </Button>
                      )}
                      {row.canRepair && (
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={runningKey === `repair:${row.recordTaskId}`}
                          onClick={() => void repairRecordingArtifact(row)}
                        >
                          非破坏修复
                        </Button>
                      )}
                      {row.canRetryRoom && (
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={runningKey === `retry:${row.liveRoomId}`}
                          onClick={() => void retryLiveRoom(row.liveRoomId)}
                        >
                          重新开录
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
                      <TableHead className='w-[230px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {recordingFailures.map((row) => (
                      <TableRow key={row.recordTaskId} className='align-top'>
                        <TableCell className='ps-4'>
                          <div className='text-sm font-medium'>{row.liveRoomTitle}</div>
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
                            status={row.isRepairing ? 'processing' : 'warn'}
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
                            {row.filePath || '-'}
                          </div>
                          <div className='mt-1 text-xs text-muted-foreground'>
                            {formatDuration(row.durationSeconds)} · {formatBytes(row.fileSizeBytes)}
                          </div>
                        </TableCell>
                        <TableCell className='pe-4'>
                          <div className='flex flex-wrap items-center justify-end gap-1.5'>
                            {row.canAccept && (
                              <Button
                                size='sm'
                                disabled={runningKey === `accept:${row.recordTaskId}`}
                                onClick={() => handleAcceptClick(row)}
                              >
                                确认有效
                              </Button>
                            )}
                            {row.canRepair && (
                              <Button
                                size='sm'
                                variant='outline'
                                disabled={runningKey === `repair:${row.recordTaskId}`}
                                onClick={() => void repairRecordingArtifact(row)}
                              >
                                修复
                              </Button>
                            )}
                            {row.canRetryRoom && (
                              <Button
                                size='sm'
                                variant='outline'
                                disabled={runningKey === `retry:${row.liveRoomId}`}
                                onClick={() => void retryLiveRoom(row.liveRoomId)}
                              >
                                开录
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
                page={recordingFailurePage}
                totalPages={Math.max(1, Math.ceil(recordingFailureTotal / recordingFailurePageSize))}
                onPageChange={handleRecordingFailurePage}
              />
            </div>
          </Card>
        </TabsContent>

        <TabsContent value='live-rooms'>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-wrap items-center justify-between gap-3 border-b px-5 py-4'>
              <div className='flex items-center gap-2'>
                <h2 className='text-sm font-semibold'>可重试开录的直播间</h2>
                <span className='text-xs text-muted-foreground'>{liveRooms.length} 个</span>
              </div>
              <Button
                size='sm'
                disabled={retryAllLoading || liveRooms.length === 0}
                onClick={() => void retryAllLiveRooms()}
              >
                重试全部直播间
              </Button>
            </div>
            {!loading && liveRooms.length === 0 ? (
              <div className='p-4'>
                <EmptyState title='暂无可重试的直播间' />
              </div>
            ) : isMobile ? (
              <div className='grid gap-3 p-4'>
                {liveRooms.map((row) => (
                  <article key={row.liveRoomId} className='grid gap-3 rounded-xl border bg-card p-4'>
                    <div className='flex items-start justify-between gap-3'>
                      <div className='min-w-0'>
                        <div className='text-sm font-semibold'>{liveRoomTitle(row)}</div>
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

                    <div className='rounded-lg bg-muted/40 p-3 text-xs'>
                      <div className='text-xs text-muted-foreground'>最近决策</div>
                      <div className='mt-0.5 break-words'>{autoStartDecisionSummary(row)}</div>
                      {row.lastAutoStartDecisionDetail && (
                        <div className='mt-1.5 text-xs leading-relaxed break-words text-muted-foreground'>
                          {row.lastAutoStartDecisionDetail}
                        </div>
                      )}
                    </div>

                    <div>
                      <Button
                        size='sm'
                        disabled={runningKey === `retry:${row.liveRoomId}`}
                        onClick={() => void retryLiveRoom(row.liveRoomId)}
                      >
                        立即重试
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
                          <div className='text-sm font-medium'>{liveRoomTitle(row)}</div>
                          <div className='mt-0.5 text-xs text-muted-foreground'>
                            {row.anchorName || '未知主播'} · <span className='font-mono'>{row.roomId}</span>
                          </div>
                        </TableCell>
                        <TableCell>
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
                        <TableCell className='text-xs text-muted-foreground'>
                          {formatDate(row.lastCheckedAt)}
                        </TableCell>
                        <TableCell className='pe-4 text-right'>
                          <Button
                            size='sm'
                            variant='outline'
                            disabled={runningKey === `retry:${row.liveRoomId}`}
                            onClick={() => void retryLiveRoom(row.liveRoomId)}
                          >
                            立即重试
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

        <TabsContent value='finalizations'>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-wrap items-center justify-between gap-3 border-b px-5 py-4'>
              <div className='flex items-center gap-2'>
                <h2 className='text-sm font-semibold'>可恢复的 MP4 转码任务</h2>
                <span className='text-xs text-muted-foreground'>{finalizations.length} 个</span>
              </div>
              <Button
                size='sm'
                disabled={resumeAllLoading || finalizations.length === 0}
                onClick={() => void resumeAllFinalizations()}
              >
                恢复全部转码
              </Button>
            </div>
            {!loading && finalizations.length === 0 ? (
              <div className='p-4'>
                <EmptyState title='暂无可恢复的转码任务' />
              </div>
            ) : isMobile ? (
              <div className='grid gap-3 p-4'>
                {finalizations.map((row) => (
                  <article key={row.recordTaskId} className='grid gap-3 rounded-xl border bg-card p-4'>
                    <div className='flex items-start justify-between gap-3'>
                      <div className='min-w-0'>
                        <div className='text-sm font-semibold'>{finalizationTitle(row)}</div>
                        <div className='mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                          <PlatformMark name={row.platformName} /> · Segment #{row.segmentIndex}
                        </div>
                      </div>
                      <StatusBadge
                        size='sm'
                        label={taskStatusLabelMap[row.status]}
                        status={row.status}
                        context='task'
                      />
                    </div>

                    <div className='grid grid-cols-2 gap-2.5 rounded-lg bg-muted/40 p-3 text-xs'>
                      <div className='min-w-0'>
                        <div className='text-xs text-muted-foreground'>房间 ID</div>
                        <div className='mt-0.5 font-mono break-all'>{row.roomId}</div>
                      </div>
                      <div className='min-w-0'>
                        <div className='text-xs text-muted-foreground'>结束时间</div>
                        <div className='mt-0.5'>{formatDate(row.endedAt || row.createdAt)}</div>
                      </div>
                      <div className='col-span-2 min-w-0'>
                        <div className='text-xs text-muted-foreground'>原因</div>
                        <div className='mt-0.5 break-words'>{row.reason || '可继续恢复转码'}</div>
                      </div>
                      {row.outputFilePath && (
                        <div className='col-span-2 min-w-0'>
                          <div className='text-xs text-muted-foreground'>输出路径</div>
                          <div className='mt-0.5 font-mono text-xs break-all text-muted-foreground'>
                            {row.outputFilePath}
                          </div>
                        </div>
                      )}
                    </div>

                    <div>
                      <Button
                        size='sm'
                        disabled={runningKey === `resume:${row.recordTaskId}`}
                        onClick={() => void resumeFinalization(row.recordTaskId)}
                      >
                        恢复转码
                      </Button>
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              <div className='overflow-x-auto'>
                <Table className='min-w-[940px]'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='min-w-[220px] ps-4'>任务</TableHead>
                      <TableHead className='w-[110px]'>状态</TableHead>
                      <TableHead className='min-w-[300px]'>原因</TableHead>
                      <TableHead className='w-[160px]'>结束时间</TableHead>
                      <TableHead className='w-[120px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {finalizations.map((row) => (
                      <TableRow key={row.recordTaskId} className='align-top'>
                        <TableCell className='ps-4'>
                          <div className='text-sm font-medium'>{finalizationTitle(row)}</div>
                          <div className='mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground'>
                            <PlatformMark name={row.platformName} /> · Segment #{row.segmentIndex}
                          </div>
                          <div className='mt-0.5 font-mono text-xs text-muted-foreground'>
                            {row.roomId}
                          </div>
                        </TableCell>
                        <TableCell>
                          <StatusBadge
                            size='sm'
                            label={taskStatusLabelMap[row.status]}
                            status={row.status}
                            context='task'
                          />
                        </TableCell>
                        <TableCell>
                          <div className='text-xs leading-relaxed text-muted-foreground'>
                            {row.reason || '可继续恢复转码'}
                          </div>
                          {row.outputFilePath && (
                            <div className='mt-1 max-w-[360px] truncate font-mono text-xs text-muted-foreground' title={row.outputFilePath}>
                              {row.outputFilePath}
                            </div>
                          )}
                        </TableCell>
                        <TableCell className='text-xs text-muted-foreground'>
                          {formatDate(row.endedAt || row.createdAt)}
                        </TableCell>
                        <TableCell className='pe-4 text-right'>
                          <Button
                            size='sm'
                            variant='outline'
                            disabled={runningKey === `resume:${row.recordTaskId}`}
                            onClick={() => void resumeFinalization(row.recordTaskId)}
                          >
                            恢复转码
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

        <TabsContent value='merged'>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex items-center justify-between border-b px-5 py-4'>
              <h2 className='text-sm font-semibold'>短分片合并记录</h2>
              <span className='text-xs text-muted-foreground'>{mergedArtifacts.length} 条</span>
            </div>
            {mergedArtifacts.length === 0 ? (
              <div className='p-4'>
                <EmptyState title='暂无合并记录' />
              </div>
            ) : isMobile ? (
              <div className='grid gap-3 p-4'>
                {mergedArtifacts.map((row) => (
                  <article key={row.sourceRecordTaskId} className='grid gap-3 rounded-xl border bg-card p-4'>
                    <div className='flex items-start justify-between gap-3'>
                      <div className='min-w-0'>
                        <div className='font-mono text-sm font-semibold'>
                          源分片 {row.sourceRecordTaskId.slice(0, 8)}
                        </div>
                        <div className='mt-1 text-xs text-muted-foreground'>
                          {formatDuration(row.sourceDurationSeconds)} · {formatDate(row.createdAt)}
                        </div>
                      </div>
                      <StatusBadge
                        size='sm'
                        label={row.mergedIntoRecordTaskId ? '已合并' : '仅恢复保留'}
                        status='completed'
                      />
                    </div>
                    <div className='grid gap-2 rounded-lg bg-muted/40 p-3 text-xs'>
                      <div>
                        <div className='text-xs text-muted-foreground'>合并结果</div>
                        <div className='mt-0.5 font-mono text-xs break-all'>
                          {row.mergedVideoPath || '未生成独立结果'}
                        </div>
                      </div>
                      <div>
                        <div className='text-xs text-muted-foreground'>恢复目录</div>
                        <div className='mt-0.5 font-mono text-xs break-all'>
                          {row.recoveryDirectory || '-'}
                        </div>
                      </div>
                      <div>
                        <div className='text-xs text-muted-foreground'>恢复清单</div>
                        <div className='mt-0.5 font-mono text-xs break-all'>
                          {row.manifestPath || '-'}
                        </div>
                      </div>
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              <div className='overflow-x-auto'>
                <Table className='min-w-[900px]'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='min-w-[180px] ps-4'>源分片</TableHead>
                      <TableHead className='w-[100px]'>状态</TableHead>
                      <TableHead className='min-w-[280px]'>合并结果</TableHead>
                      <TableHead className='min-w-[320px] pe-4'>恢复目录 / 清单</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {mergedArtifacts.map((row) => (
                      <TableRow key={row.sourceRecordTaskId} className='align-top'>
                        <TableCell className='ps-4'>
                          <div className='font-mono text-xs font-semibold'>
                            {row.sourceRecordTaskId.slice(0, 8)}
                          </div>
                          <div className='mt-1 text-xs text-muted-foreground'>
                            {formatDuration(row.sourceDurationSeconds)} · {formatDate(row.createdAt)}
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
                          {row.mergedVideoPath || '未生成独立结果'}
                        </TableCell>
                        <TableCell className='pe-4'>
                          <div className='font-mono text-xs break-all text-muted-foreground'>
                            {row.recoveryDirectory || '-'}
                          </div>
                          <div className='mt-1 font-mono text-xs break-all text-muted-foreground'>
                            {row.manifestPath || '未找到清单'}
                          </div>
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

      <ConfirmDialog
        open={!!pendingAccept}
        onOpenChange={(open) => {
          if (!open) setPendingAccept(null)
        }}
        title='确认认领短分片'
        desc={
          pendingAccept
            ? `该分片只有 ${formatDuration(pendingAccept.durationSeconds)}。确认后它会转为待上传，但不会自动上传。`
            : ''
        }
        confirmText='确认认领'
        cancelBtnText='取消'
        destructive
        handleConfirm={() => {
          const item = pendingAccept
          setPendingAccept(null)
          if (item) {
            void acceptRecordingArtifact(item, true)
          }
        }}
      />
    </Main>
  )
}
