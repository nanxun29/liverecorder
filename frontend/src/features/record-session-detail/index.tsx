import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { ArrowLeft, Loader2, RefreshCw, StopCircle, Upload } from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useDanmakuPlayer } from '@/hooks/use-danmaku-player'
import { useIsMobile } from '@/hooks/use-mobile'
import { DanmakuPlayer } from '@/components/player/danmaku-player'
import { PlatformMark } from '@/components/platform-mark'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { StatusBadge } from '@/components/status-badge'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import type {
  RecordPreviewTicket,
  RecordSessionDetail,
  RecordSessionHeatBucket,
  RecordSessionTimelineEvent,
  RecordSessionTimelineSegment
} from '@/types'
import {
  formatQualityLabel,
  logLevelLabelMap,
  outputFormatLabelMap,
  platformLabelMap,
  saveModeLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap
} from '@/types'
import { cn } from '@/lib/utils'
import { formatDate, formatDurationSeconds, formatFileSize } from '@/lib/format'

const LAYERS = [
  { key: 'session', label: '会话' },
  { key: 'segments', label: '分片' },
  { key: 'processing', label: '转码' },
  { key: 'danmaku', label: '弹幕' },
  { key: 'automation', label: '脚本 / Webhook' }
] as const

const ACTIVE_SESSION_STATUSES = new Set([1, 2, 3, 7])

function segmentToneClass(status: number) {
  if (status === 2) return 'bg-emerald-600'
  if (status === 5) return 'bg-red-600'
  if (status === 4 || status === 6) return 'bg-slate-500'
  return 'bg-amber-500'
}

function logLevelStatus(level?: number) {
  if (level === 3) return 'error'
  if (level === 2) return 'warn'
  return 'info'
}

function Meta({
  label,
  children,
  className
}: {
  label: string
  children: React.ReactNode
  className?: string
}) {
  return (
    <div className={cn('min-w-0', className)}>
      <dt className='text-xs text-muted-foreground'>{label}</dt>
      <dd className='mt-0.5 text-[13px] leading-relaxed break-words'>{children}</dd>
    </div>
  )
}

export function RecordSessionDetailPage({ id }: { id: string }) {
  const navigate = useNavigate()
  const isMobile = useIsMobile()
  const { submitJob } = useJobSubmission()

  const [loading, setLoading] = useState(false)
  const [uploadLoading, setUploadLoading] = useState(false)
  const [stopping, setStopping] = useState(false)
  const [stopConfirmOpen, setStopConfirmOpen] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [detail, setDetail] = useState<RecordSessionDetail | null>(null)
  const [visibleLayers, setVisibleLayers] = useState<string[]>(() => LAYERS.map((item) => item.key))

  // Danmaku replay dialog
  const {
    danmakuEvents: replayDanmakuEvents,
    loading: replayDanmakuLoading,
    loadTaskDanmaku,
    clear: clearDanmaku
  } = useDanmakuPlayer()
  const [danmakuDialogVisible, setDanmakuDialogVisible] = useState(false)
  const [danmakuDialogTitle, setDanmakuDialogTitle] = useState('')
  const [danmakuPreviewUrl, setDanmakuPreviewUrl] = useState('')
  const [danmakuPreviewLoading, setDanmakuPreviewLoading] = useState(false)
  const [danmakuPreviewMessage, setDanmakuPreviewMessage] = useState('')
  const detailAbortRef = useRef<AbortController | null>(null)
  const previewAbortRef = useRef<AbortController | null>(null)

  const loadDetail = useCallback(async () => {
    detailAbortRef.current?.abort()
    const controller = new AbortController()
    detailAbortRef.current = controller

    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<RecordSessionDetail>(`/record-sessions/${id}`, {
        signal: controller.signal
      })
      if (controller.signal.aborted) return
      setDetail(data)
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      setLoadError(getApiErrorMessage(error, '会话详情加载失败，请稍后重试。'))
    } finally {
      if (detailAbortRef.current === controller) {
        detailAbortRef.current = null
        setLoading(false)
      }
    }
  }, [id])

  useEffect(() => {
    void loadDetail()
    return () => {
      detailAbortRef.current?.abort()
      previewAbortRef.current?.abort()
    }
  }, [loadDetail])

  async function uploadSessionArtifacts() {
    setUploadLoading(true)

    try {
      await submitJob(`/record-sessions/${id}/upload`, undefined, {
        successMessage: '会话上传已提交，可在顶部进度栏查看或取消',
        onSettled: () => {
          void loadDetail()
        }
      })
    } finally {
      setUploadLoading(false)
    }
  }

  async function stopCurrentSession() {
    const previousStatus = detail?.session.status
    setStopping(true)
    setDetail((prev) => (prev ? { ...prev, session: { ...prev.session, status: 3 } } : prev))
    try {
      await apiClient.post(`/record-sessions/${id}/stop`)
      toast.success('已发送停止会话请求')
      void loadDetail()
    } catch (error) {
      if (previousStatus !== undefined) {
        setDetail((prev) =>
          prev ? { ...prev, session: { ...prev.session, status: previousStatus } } : prev
        )
      }
      toast.error(getApiErrorMessage(error, '停止会话失败，请稍后重试'))
    } finally {
      setStopping(false)
    }
  }

  async function openDanmakuReplay(recordTaskId: string, segmentIndex: number) {
    previewAbortRef.current?.abort()
    const controller = new AbortController()
    previewAbortRef.current = controller

    setDanmakuDialogVisible(true)
    setDanmakuDialogTitle(`弹幕回放 — 分片 #${segmentIndex}`)
    setDanmakuPreviewUrl('')
    setDanmakuPreviewMessage('')
    clearDanmaku()

    // Fetch danmaku independently so the video player opens as soon as preview-ticket resolves
    void loadTaskDanmaku(recordTaskId)

    setDanmakuPreviewLoading(true)
    try {
      const { data } = await apiClient.post<RecordPreviewTicket>(
        `/record-tasks/${recordTaskId}/preview-ticket`,
        undefined,
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setDanmakuPreviewUrl(data.url)
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      setDanmakuPreviewMessage('无法加载视频预览，请稍后重试。')
    } finally {
      if (previewAbortRef.current === controller) {
        previewAbortRef.current = null
        setDanmakuPreviewLoading(false)
      }
    }
  }

  function closeDanmakuDialog() {
    previewAbortRef.current?.abort()
    previewAbortRef.current = null
    setDanmakuDialogVisible(false)
    setDanmakuPreviewUrl('')
    setDanmakuPreviewLoading(false)
    setDanmakuPreviewMessage('')
    clearDanmaku()
  }

  function toggleLayerVisibility(layer: string) {
    setVisibleLayers((current) =>
      current.includes(layer) ? current.filter((item) => item !== layer) : [...current, layer]
    )
  }

  function openTaskDetail(recordTaskId?: string) {
    if (!recordTaskId) {
      return
    }

    void navigate({ to: '/record-tasks/$id', params: { id: recordTaskId } })
  }

  const timeline = detail?.timeline
  const timelineDurationSeconds = (() => {
    const total = timeline?.totalDurationSeconds ?? 0
    return total > 0 ? total : 60
  })()
  const segmentItems = timeline?.segments ?? []
  const heatBuckets = timeline?.heatBuckets ?? []
  const maxHeatCount = heatBuckets.reduce((max, bucket) => Math.max(max, bucket.messageCount), 0)
  const filterTimelineEvents = (layer: string) =>
    visibleLayers.includes(layer)
      ? (timeline?.events ?? []).filter((item) => item.layer === layer)
      : []
  const sessionEvents = filterTimelineEvents('session')
  const processingEvents = filterTimelineEvents('processing')
  const danmakuEvents = filterTimelineEvents('danmaku')
  const automationEvents = filterTimelineEvents('automation')

  function toLeftStyle(offsetSeconds: number) {
    return {
      left: `${Math.min(100, Math.max(0, (offsetSeconds / timelineDurationSeconds) * 100))}%`
    }
  }

  function toSegmentStyle(segment: RecordSessionTimelineSegment) {
    const left = Math.min(100, Math.max(0, (segment.offsetSeconds / timelineDurationSeconds) * 100))
    const width = Math.max(1.2, (segment.durationSeconds / timelineDurationSeconds) * 100)
    return {
      left: `${left}%`,
      width: `${Math.min(100 - left, width)}%`
    }
  }

  function toHeatStyle(bucket: RecordSessionHeatBucket) {
    const left = Math.min(100, Math.max(0, (bucket.offsetSeconds / timelineDurationSeconds) * 100))
    const width = Math.max(1.2, (bucket.durationSeconds / timelineDurationSeconds) * 100)
    const height =
      maxHeatCount > 0
        ? `${Math.max(12, Math.round((bucket.messageCount / maxHeatCount) * 100))}%`
        : '12%'
    return {
      left: `${left}%`,
      width: `${Math.min(100 - left, width)}%`,
      height
    }
  }

  function formatEventTooltip(event: RecordSessionTimelineEvent) {
    return [
      event.title,
      event.detail,
      event.segmentIndex ? `分片 #${event.segmentIndex}` : null,
      event.level !== undefined ? `级别 ${logLevelLabelMap[event.level]}` : null,
      formatDate(event.occurredAt)
    ]
      .filter((item) => Boolean(item))
      .join('\n')
  }

  function formatSegmentTooltip(segment: RecordSessionTimelineSegment) {
    return [
      `分片 #${segment.segmentIndex}`,
      taskStatusLabelMap[segment.status],
      segment.label,
      segment.detail,
      `${formatDate(segment.startedAt)} - ${formatDate(segment.endedAt)}`
    ]
      .filter((item) => Boolean(item))
      .join('\n')
  }

  function formatHeatTooltip(bucket: RecordSessionHeatBucket) {
    return [
      `分片 #${bucket.segmentIndex}`,
      formatDate(bucket.bucketStartedAt),
      `弹幕 ${bucket.messageCount}`
    ].join('\n')
  }

  const canReplaySegment = (row: RecordSessionTimelineSegment) =>
    (row.status === 4 || row.status === 6) &&
    detail?.session.outputFormat === 0 &&
    !row.label?.toLowerCase().endsWith('.ts')

  const segmentTable = (
    <div className='overflow-x-auto rounded-xl border'>
      <Table>
        <TableHeader>
          <TableRow className='bg-muted/30 hover:bg-muted/30'>
            <TableHead className='w-[90px]'>分片</TableHead>
            <TableHead className='w-[120px]'>状态</TableHead>
            <TableHead className='min-w-[320px]'>文件</TableHead>
            <TableHead className='w-[180px]'>开始</TableHead>
            <TableHead className='w-[180px]'>结束</TableHead>
            <TableHead className='w-[100px]'>时长</TableHead>
            <TableHead className='w-[220px]'>操作</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {segmentItems.map((row) => (
            <TableRow key={row.recordTaskId}>
              <TableCell className='font-mono text-xs'>#{row.segmentIndex}</TableCell>
              <TableCell>
                <StatusBadge
                  size='sm'
                  context='task'
                  status={row.status}
                  label={taskStatusLabelMap[row.status]}
                />
              </TableCell>
              <TableCell className='font-mono text-xs break-all text-muted-foreground'>
                {row.label || '--'}
              </TableCell>
              <TableCell className='text-xs whitespace-nowrap'>{formatDate(row.startedAt)}</TableCell>
              <TableCell className='text-xs whitespace-nowrap'>{formatDate(row.endedAt)}</TableCell>
              <TableCell className='text-xs'>{formatDurationSeconds(row.durationSeconds)}</TableCell>
              <TableCell>
                <div className='flex items-center gap-1.5'>
                  <Button size='sm' variant='outline' onClick={() => openTaskDetail(row.recordTaskId)}>
                    查看分片
                  </Button>
                  <Button
                    size='sm'
                    variant='default'
                    disabled={!canReplaySegment(row)}
                    onClick={() => void openDanmakuReplay(row.recordTaskId, row.segmentIndex)}
                  >
                    弹幕回放
                  </Button>
                </div>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  )

  const sessionIsActive = detail ? ACTIVE_SESSION_STATUSES.has(detail.session.status) : false

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='会话详情'
        actions={
          <>
            <Button
              variant='outline'
              onClick={() => {
                if (window.history.length > 1) {
                  window.history.back()
                } else {
                  void navigate({ to: '/record-tasks' })
                }
              }}
            >
              <ArrowLeft className='size-4' />
              返回
            </Button>
            <Button variant='outline' disabled={loading} onClick={() => void loadDetail()}>
              <RefreshCw className={cn('size-4', loading && 'animate-spin')} />
              刷新
            </Button>
            {sessionIsActive && (
              <Button
                variant='outline'
                className='text-destructive hover:text-destructive'
                disabled={stopping}
                onClick={() => setStopConfirmOpen(true)}
              >
                {stopping ? (
                  <Loader2 className='size-4 animate-spin' />
                ) : (
                  <StopCircle className='size-4' />
                )}
                停止会话
              </Button>
            )}
            <Button
              disabled={uploadLoading}
              onClick={() => void uploadSessionArtifacts()}
            >
              {uploadLoading ? (
                <Loader2 className='size-4 animate-spin' />
              ) : (
                <Upload className='size-4' />
              )}
              上传会话
            </Button>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadDetail()}
          retrying={loading}
        />
      )}

      {loading && !detail ? (
        <div className='space-y-4'>
          <Skeleton className='h-56 w-full rounded-xl' />
          <Skeleton className='h-72 w-full rounded-xl' />
          <Skeleton className='h-64 w-full rounded-xl' />
        </div>
      ) : detail ? (
        <>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-col gap-4 p-5'>
              <div className='flex flex-wrap items-start justify-between gap-3'>
                <div className='min-w-0 space-y-1'>
                  <div className='flex flex-wrap items-center gap-2'>
                    <CardTitle className='text-lg font-semibold tracking-tight'>
                      {detail.session.liveRoomTitle}
                    </CardTitle>
                    <StatusBadge
                      context={detail.session.isRecovering ? 'generic' : 'session'}
                      status={detail.session.isRecovering ? 'retrying' : detail.session.status}
                      label={
                        detail.session.isRecovering
                          ? '恢复中'
                          : sessionStatusLabelMap[detail.session.status]
                      }
                    />
                  </div>
                  <div className='flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground'>
                    <span>{detail.session.anchorName || '未知主播'}</span>
                    <span>·</span>
                    <PlatformMark name={platformLabelMap[detail.session.platform]} />
                    <span>·</span>
                    <span className='font-mono'>{detail.session.roomId}</span>
                    <span>·</span>
                    <span className='font-mono'>会话 {detail.session.id.slice(0, 8)}</span>
                  </div>
                </div>
                {detail.session.isRecovering && (
                  <div className='rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-xs text-amber-700 dark:text-amber-300'>
                    <div className='font-medium'>录制连接正在自动恢复</div>
                    <div className='mt-0.5 text-amber-700/80 dark:text-amber-300/80'>
                      {detail.session.recoveryReason || '正在等待下一次自动重试'}
                    </div>
                  </div>
                )}
              </div>

              <dl className='grid grid-cols-2 gap-x-4 gap-y-4 border-t pt-4 sm:grid-cols-4'>
                <Meta label='画质'>{formatQualityLabel(detail.session.preferredQuality)}</Meta>
                <Meta label='保存模式'>{saveModeLabelMap[detail.session.saveMode]}</Meta>
                <Meta label='输出格式'>{outputFormatLabelMap[detail.session.outputFormat]}</Meta>
                <Meta label='分片数量'>{detail.session.segmentCount}</Meta>
                <Meta label='总文件大小'>{formatFileSize(detail.session.totalFileSizeBytes)}</Meta>
                <Meta label='弹幕事件'>{detail.session.totalDanmakuMessageCount}</Meta>
                <Meta label='开始时间'>
                  {formatDate(detail.session.startedAt || detail.session.createdAt)}
                </Meta>
                <Meta label='结束时间'>{formatDate(detail.session.endedAt)}</Meta>
                {detail.session.errorMessage && (
                  <Meta label='错误信息' className='col-span-2 text-destructive sm:col-span-4'>
                    <span className='text-destructive'>{detail.session.errorMessage}</span>
                  </Meta>
                )}
              </dl>
            </div>
          </Card>

          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex flex-col gap-3 border-b px-4 py-3 xl:flex-row xl:items-center xl:justify-between'>
              <div className='flex flex-wrap items-center gap-3'>
                <CardTitle className='text-sm font-semibold'>整场事件时间轴</CardTitle>
                <span className='text-xs text-muted-foreground'>
                  锚点 {formatDate(detail.timeline.anchorAt)} · 总跨度{' '}
                  {formatDurationSeconds(detail.timeline.totalDurationSeconds)}
                </span>
              </div>
              <div className='flex flex-wrap gap-1.5'>
                {LAYERS.map((item) => {
                  const active = visibleLayers.includes(item.key)
                  return (
                    <button
                      key={item.key}
                      type='button'
                      className={cn(
                        'inline-flex h-7 items-center rounded-full border px-2.5 text-xs transition-colors',
                        active
                          ? 'border-primary/30 bg-primary/10 font-medium text-primary'
                          : 'border-border bg-background text-muted-foreground hover:bg-accent'
                      )}
                      onClick={() => toggleLayerVisibility(item.key)}
                    >
                      {item.label}
                    </button>
                  )
                })}
              </div>
            </div>
            <div className='grid gap-5 p-5'>
              {visibleLayers.includes('session') && (
                <section className='grid gap-2'>
                  <div className='flex items-center gap-2 text-xs font-medium'>
                    <span className='size-2 rounded-full bg-primary' />
                    会话
                  </div>
                  <div className='relative min-h-[44px] py-2'>
                    <div className='absolute inset-x-0 top-1/2 h-0.5 -translate-y-1/2 bg-border' />
                    {sessionEvents.map((event) => (
                      <Tooltip key={event.id}>
                        <TooltipTrigger asChild>
                          <button
                            type='button'
                            className='absolute top-1/2 -ml-1.5 size-3 -translate-y-1/2 rounded-full bg-primary shadow-sm'
                            style={toLeftStyle(event.offsetSeconds)}
                          />
                        </TooltipTrigger>
                        <TooltipContent className='max-w-xs whitespace-pre-line'>
                          {formatEventTooltip(event)}
                        </TooltipContent>
                      </Tooltip>
                    ))}
                  </div>
                </section>
              )}

              {visibleLayers.includes('segments') && (
                <section className='grid gap-2'>
                  <div className='flex items-center gap-2 text-xs font-medium'>
                    <span className='size-2 rounded-full bg-emerald-500' />
                    分片
                  </div>
                  <div className='relative min-h-[48px] py-2'>
                    <div className='absolute inset-x-0 top-1/2 h-0.5 -translate-y-1/2 bg-border' />
                    {segmentItems.map((segment) => (
                      <Tooltip key={segment.recordTaskId}>
                        <TooltipTrigger asChild>
                          <button
                            type='button'
                            className={cn(
                              'absolute top-1/2 -mt-2.5 h-5 min-w-3.5 overflow-hidden rounded-md text-xs leading-5 font-semibold text-white',
                              segmentToneClass(segment.status)
                            )}
                            style={toSegmentStyle(segment)}
                            onClick={() => openTaskDetail(segment.recordTaskId)}
                          >
                            #{segment.segmentIndex}
                          </button>
                        </TooltipTrigger>
                        <TooltipContent className='max-w-xs whitespace-pre-line'>
                          {formatSegmentTooltip(segment)}
                        </TooltipContent>
                      </Tooltip>
                    ))}
                  </div>
                </section>
              )}

              {visibleLayers.includes('processing') && (
                <section className='grid gap-2'>
                  <div className='flex items-center gap-2 text-xs font-medium'>
                    <span className='size-2 rounded-full bg-amber-500' />
                    转码
                  </div>
                  <div className='relative min-h-[40px] py-2'>
                    <div className='absolute inset-x-0 top-1/2 h-0.5 -translate-y-1/2 bg-border' />
                    {processingEvents.map((event) => (
                      <Tooltip key={event.id}>
                        <TooltipTrigger asChild>
                          <button
                            type='button'
                            className='absolute top-1/2 -ml-1.5 size-3 -translate-y-1/2 rounded-full bg-amber-500 shadow-sm'
                            style={toLeftStyle(event.offsetSeconds)}
                            onClick={() => openTaskDetail(event.recordTaskId)}
                          />
                        </TooltipTrigger>
                        <TooltipContent className='max-w-xs whitespace-pre-line'>
                          {formatEventTooltip(event)}
                        </TooltipContent>
                      </Tooltip>
                    ))}
                  </div>
                </section>
              )}

              {visibleLayers.includes('danmaku') && (
                <section className='grid gap-2'>
                  <div className='flex items-center gap-2 text-xs font-medium'>
                    <span className='size-2 rounded-full bg-emerald-500/70' />
                    弹幕
                  </div>
                  <div className='relative min-h-[86px] py-2'>
                    <div className='absolute inset-x-0 top-1/2 h-0.5 -translate-y-1/2 bg-border' />
                    {heatBuckets.map((bucket) => (
                      <Tooltip key={`${bucket.recordTaskId}-${bucket.bucketStartedAt}`}>
                        <TooltipTrigger asChild>
                          <button
                            type='button'
                            className='absolute bottom-0 min-w-1.5 rounded-t-md bg-emerald-500/70'
                            style={toHeatStyle(bucket)}
                            onClick={() => openTaskDetail(bucket.recordTaskId)}
                          />
                        </TooltipTrigger>
                        <TooltipContent className='max-w-xs whitespace-pre-line'>
                          {formatHeatTooltip(bucket)}
                        </TooltipContent>
                      </Tooltip>
                    ))}
                    {danmakuEvents.map((event) => (
                      <Tooltip key={event.id}>
                        <TooltipTrigger asChild>
                          <button
                            type='button'
                            className='absolute top-1/2 -ml-1.5 size-3 -translate-y-1/2 rounded-full bg-emerald-500 shadow-sm'
                            style={toLeftStyle(event.offsetSeconds)}
                            onClick={() => openTaskDetail(event.recordTaskId)}
                          />
                        </TooltipTrigger>
                        <TooltipContent className='max-w-xs whitespace-pre-line'>
                          {formatEventTooltip(event)}
                        </TooltipContent>
                      </Tooltip>
                    ))}
                  </div>
                </section>
              )}

              {visibleLayers.includes('automation') && (
                <section className='grid gap-2'>
                  <div className='flex items-center gap-2 text-xs font-medium'>
                    <span className='size-2 rounded-full bg-violet-600' />
                    脚本 / Webhook
                  </div>
                  <div className='relative min-h-[40px] py-2'>
                    <div className='absolute inset-x-0 top-1/2 h-0.5 -translate-y-1/2 bg-border' />
                    {automationEvents.map((event) => (
                      <Tooltip key={event.id}>
                        <TooltipTrigger asChild>
                          <button
                            type='button'
                            className='absolute top-1/2 -ml-1.5 size-3 -translate-y-1/2 rounded-full bg-violet-600 shadow-sm'
                            style={toLeftStyle(event.offsetSeconds)}
                            onClick={() => openTaskDetail(event.recordTaskId)}
                          />
                        </TooltipTrigger>
                        <TooltipContent className='max-w-xs whitespace-pre-line'>
                          {formatEventTooltip(event)}
                        </TooltipContent>
                      </Tooltip>
                    ))}
                  </div>
                </section>
              )}
            </div>
          </Card>

          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex items-center justify-between border-b px-4 py-3'>
              <CardTitle className='text-sm font-semibold'>分片列表</CardTitle>
              <span className='text-xs text-muted-foreground'>{segmentItems.length} 个分片</span>
            </div>
            <div className='p-4'>
              {isMobile ? (
                <div className='grid gap-3'>
                  {segmentItems.map((row) => (
                    <article
                      key={row.recordTaskId}
                      className='segment-card grid min-w-0 gap-3 overflow-hidden rounded-xl border bg-card p-3.5'
                    >
                      <div className='flex items-start justify-between gap-3'>
                        <span className='grid min-w-0 gap-1'>
                          <strong className='font-mono text-[13px]'>
                            分片 #{row.segmentIndex}
                          </strong>
                          <small className='text-xs text-muted-foreground'>
                            {formatDurationSeconds(row.durationSeconds)} ·{' '}
                            {formatDate(row.startedAt)}
                          </small>
                        </span>
                        <StatusBadge
                          size='sm'
                          context='task'
                          status={row.status}
                          label={taskStatusLabelMap[row.status]}
                        />
                      </div>

                      <div className='rounded-lg bg-muted/40 p-2.5 font-mono text-xs break-all text-muted-foreground'>
                        {row.label || '--'}
                      </div>

                      <div className='segment-card__actions flex items-center gap-2 border-t pt-3'>
                        <Button size='sm' className='flex-1' onClick={() => openTaskDetail(row.recordTaskId)}>
                          查看分片
                        </Button>
                        <Button
                          size='sm'
                          variant='outline'
                          disabled={!canReplaySegment(row)}
                          onClick={() => void openDanmakuReplay(row.recordTaskId, row.segmentIndex)}
                        >
                          弹幕回放
                        </Button>
                      </div>
                    </article>
                  ))}
                </div>
              ) : (
                segmentTable
              )}
            </div>
          </Card>

          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex items-center justify-between border-b px-4 py-3'>
              <CardTitle className='text-sm font-semibold'>原始关联日志</CardTitle>
              <span className='text-xs text-muted-foreground'>{detail.logs.length} 条</span>
            </div>
            <div className='overflow-x-auto'>
              <Table>
                <TableHeader>
                  <TableRow className='bg-muted/30 hover:bg-muted/30'>
                    <TableHead className='w-[82px]'>级别</TableHead>
                    <TableHead className='w-[120px]'>分类</TableHead>
                    <TableHead className='min-w-[240px]'>消息</TableHead>
                    <TableHead className='min-w-[300px]'>详情</TableHead>
                    <TableHead className='w-[170px]'>时间</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {detail.logs.length === 0 ? (
                    <TableRow>
                      <TableCell
                        colSpan={5}
                        className='py-10 text-center text-sm text-muted-foreground'
                      >
                        暂无关联日志
                      </TableCell>
                    </TableRow>
                  ) : (
                    detail.logs.map((row) => (
                      <TableRow key={row.id} className='align-top'>
                        <TableCell>
                          <StatusBadge
                            size='sm'
                            status={logLevelStatus(row.level)}
                            label={logLevelLabelMap[row.level]}
                          />
                        </TableCell>
                        <TableCell className='text-xs text-muted-foreground'>{row.category}</TableCell>
                        <TableCell className='text-[13px]'>{row.message}</TableCell>
                        <TableCell className='font-mono text-xs break-all whitespace-pre-wrap text-muted-foreground'>
                          {row.detail || '--'}
                        </TableCell>
                        <TableCell className='text-xs whitespace-nowrap text-muted-foreground'>
                          {formatDate(row.createdAt)}
                        </TableCell>
                      </TableRow>
                    ))
                  )}
                </TableBody>
              </Table>
            </div>
          </Card>
        </>
      ) : null}

      <Dialog
        open={danmakuDialogVisible}
        onOpenChange={(open) => {
          if (!open) {
            closeDanmakuDialog()
          } else {
            setDanmakuDialogVisible(true)
          }
        }}
      >
        <DialogContent className='w-[92vw] sm:max-w-5xl'>
          <DialogHeader>
            <DialogTitle className='flex flex-wrap items-center gap-2'>
              <span>{danmakuDialogTitle}</span>
              {replayDanmakuLoading && (
                <span className='inline-flex items-center gap-1 text-xs font-normal text-muted-foreground'>
                  <Loader2 className='size-3 animate-spin' />
                  弹幕加载中…
                </span>
              )}
            </DialogTitle>
            <DialogDescription className='sr-only'>视频与弹幕回放</DialogDescription>
          </DialogHeader>
          {danmakuPreviewLoading ? (
            <div className='grid min-h-[240px] place-items-center rounded-xl border border-dashed bg-muted/40 p-6 text-sm text-muted-foreground'>
              正在准备预览资源…
            </div>
          ) : danmakuPreviewMessage ? (
            <div className='grid min-h-[240px] place-items-center rounded-xl border border-dashed bg-muted/40 p-6 text-sm text-muted-foreground'>
              {danmakuPreviewMessage}
            </div>
          ) : danmakuPreviewUrl ? (
            <DanmakuPlayer videoSrc={danmakuPreviewUrl} danmakuEvents={replayDanmakuEvents} />
          ) : (
            <div className='grid min-h-[240px] place-items-center rounded-xl border border-dashed bg-muted/40 p-6 text-sm text-muted-foreground'>
              无法加载该分片的预览。
            </div>
          )}
        </DialogContent>
      </Dialog>

      <ConfirmDialog
        open={stopConfirmOpen}
        onOpenChange={(open) => {
          if (!open) setStopConfirmOpen(false)
        }}
        title='停止录制会话'
        desc={
          detail
            ? `确认立即停止「${detail.session.liveRoomTitle}」的当前录制会话吗？停止后当前分片将立即结束并封包。`
            : ''
        }
        confirmText='确认停止'
        cancelBtnText='取消'
        destructive
        handleConfirm={() => {
          setStopConfirmOpen(false)
          void stopCurrentSession()
        }}
        className='sm:max-w-md'
      />
    </Main>
  )
}
