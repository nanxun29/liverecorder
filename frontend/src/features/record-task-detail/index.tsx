import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { ArrowLeft, Loader2, RefreshCw, Upload, Zap } from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useDanmakuPlayer } from '@/hooks/use-danmaku-player'
import { DanmakuPlayer } from '@/components/player/danmaku-player'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { StatusBadge } from '@/components/status-badge'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import type { RecordPreviewTicket, RecordTaskDetail } from '@/types'
import {
  formatQualityLabel,
  logLevelLabelMap,
  outputFormatLabelMap,
  sessionStatusLabelMap,
  taskStatusLabelMap,
  uploadStatusLabelMap
} from '@/types'
import { formatDate, formatDurationSeconds, formatFileSize } from '@/lib/format'

const activeTaskStatuses = new Set([1, 2, 3, 7])

function logLevelStatus(level: number) {
  if (level === 3) return 'error'
  if (level === 2) return 'warn'
  return 'info'
}

function formatProgress(value?: number) {
  return typeof value === 'number' && Number.isFinite(value) ? `${value.toFixed(0)}%` : '--'
}

function Info({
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

export function RecordTaskDetailPage({ id }: { id: string }) {
  const navigate = useNavigate()
  const { submitJob } = useJobSubmission()

  const [loading, setLoading] = useState(false)
  const [previewLoading, setPreviewLoading] = useState(false)
  const [manualTranscodeLoading, setManualTranscodeLoading] = useState(false)
  const [uploadLoading, setUploadLoading] = useState(false)
  const [triggerEventLoading, setTriggerEventLoading] = useState(false)
  const [detail, setDetail] = useState<RecordTaskDetail | null>(null)
  const [loadError, setLoadError] = useState('')
  const [previewUrl, setPreviewUrl] = useState('')
  const [, setPreviewExpiresAt] = useState('')
  const [previewMessage, setPreviewMessage] = useState('')

  // Danmaku replay state
  const {
    danmakuEvents,
    loading: danmakuLoading,
    loadTaskDanmaku,
    clear: clearDanmaku
  } = useDanmakuPlayer()
  const [showDanmaku, setShowDanmaku] = useState(false)
  const [danmakuLoaded, setDanmakuLoaded] = useState(false)
  const detailAbortRef = useRef<AbortController | null>(null)
  const previewAbortRef = useRef<AbortController | null>(null)

  const task = detail?.task
  const result = detail?.result

  const canManualTranscode = (() => {
    if (
      !task ||
      task.outputFormat !== 0 ||
      task.postProcessStage ||
      activeTaskStatuses.has(task.status) ||
      !result
    ) {
      return false
    }

    const resultPath = result.filePath?.toLowerCase() ?? ''
    const errorText = `${task.errorMessage ?? ''} ${result.errorMessage ?? ''}`.toLowerCase()
    return (
      resultPath.endsWith('.ts') ||
      errorText.includes('finaliz') ||
      errorText.includes('intermediate ts')
    )
  })()

  const canTriggerSegmentCompleted = (() => {
    if (!task || activeTaskStatuses.has(task.status)) {
      return false
    }

    return Boolean(result?.filePath || task.outputFilePath)
  })()

  const loadPreview = useCallback(async (current: RecordTaskDetail | null) => {
    previewAbortRef.current?.abort()
    previewAbortRef.current = null
    setPreviewUrl('')
    setPreviewExpiresAt('')
    setPreviewMessage('')
    setPreviewLoading(false)

    if (!current) {
      return
    }

    if (current.task.postProcessStage) {
      setPreviewMessage(
        current.task.postProcessDetail
          ? `${current.task.postProcessStage}：${current.task.postProcessDetail}`
          : `${current.task.postProcessStage}，完成后即可预览并拖动进度条。`
      )
      return
    }

    if (current.task.outputFormat !== 0) {
      setPreviewMessage('当前仅支持 MP4 分片预览。')
      return
    }

    if (!current.result?.filePath) {
      setPreviewMessage('当前任务缺少可预览的视频文件。')
      return
    }

    if (current.result.filePath.toLowerCase().endsWith('.ts')) {
      const resultPath = current.result.filePath.toLowerCase()
      const errorText = `${current.task.errorMessage ?? ''} ${current.result.errorMessage ?? ''}`.toLowerCase()
      const canTranscode =
        !activeTaskStatuses.has(current.task.status) &&
        !current.task.postProcessStage &&
        (resultPath.endsWith('.ts') ||
          errorText.includes('finaliz') ||
          errorText.includes('intermediate ts'))
      setPreviewMessage(
        canTranscode
          ? '当前分片仍保留中间 TS 文件，可手动触发转码后再预览。'
          : '当前分片仍保留中间 TS 文件，暂时无法直接预览。'
      )
      return
    }

    if (current.task.status !== 4 && current.task.status !== 6) {
      setPreviewMessage('当前仅支持已完成收尾的 MP4 分片预览。')
      return
    }

    if (!current.result.filePath.toLowerCase().endsWith('.mp4')) {
      setPreviewMessage('当前仅支持 MP4 分片预览。')
      return
    }

    const controller = new AbortController()
    previewAbortRef.current = controller
    setPreviewLoading(true)

    try {
      const { data } = await apiClient.post<RecordPreviewTicket>(
        `/record-tasks/${id}/preview-ticket`,
        undefined,
        { signal: controller.signal }
      )
      if (controller.signal.aborted) return
      setPreviewUrl(data.url)
      setPreviewExpiresAt(data.expiresAt)
    } catch (error: unknown) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      const message = (error as { response?: { data?: { message?: string } } })?.response?.data?.message
      setPreviewMessage(message ?? '暂时无法预览该录制文件。')
    } finally {
      if (previewAbortRef.current === controller) {
        previewAbortRef.current = null
        setPreviewLoading(false)
      }
    }
  }, [id])

  const loadDetailAndPreview = useCallback(async () => {
    detailAbortRef.current?.abort()
    previewAbortRef.current?.abort()
    const controller = new AbortController()
    detailAbortRef.current = controller

    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<RecordTaskDetail>(`/record-tasks/${id}`, {
        signal: controller.signal
      })
      if (controller.signal.aborted) return
      setDetail(data)
      // Fetch preview ticket independently so detail metadata renders immediately
      void loadPreview(data)
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) return
      setLoadError(getApiErrorMessage(error, '任务详情加载失败，请稍后重试。'))
    } finally {
      if (detailAbortRef.current === controller) {
        detailAbortRef.current = null
        setLoading(false)
      }
    }
  }, [id, loadPreview])

  useEffect(() => {
    setShowDanmaku(false)
    setDanmakuLoaded(false)
    clearDanmaku()
    void loadDetailAndPreview()
    return () => {
      detailAbortRef.current?.abort()
      previewAbortRef.current?.abort()
    }
  }, [id, loadDetailAndPreview, clearDanmaku])

  async function toggleDanmaku() {
    if (showDanmaku) {
      setShowDanmaku(false)
      return
    }

    if (!danmakuLoaded) {
      const res = await loadTaskDanmaku(id)
      if (!res.ok) {
        if (res.error) toast.warning(res.error)
        return
      }
      setDanmakuLoaded(true)
    }

    setShowDanmaku(true)
  }

  async function startManualTranscode() {
    setManualTranscodeLoading(true)

    try {
      await submitJob(`/record-tasks/${id}/transcode`, undefined, {
        successMessage: '手动转码已提交，可在顶部进度栏查看进度或取消',
        onSettled: () => {
          void loadDetailAndPreview()
        }
      })
    } finally {
      setManualTranscodeLoading(false)
    }
  }

  async function uploadTaskArtifacts() {
    setUploadLoading(true)

    try {
      await submitJob(`/record-tasks/${id}/upload`, undefined, {
        successMessage: '上传已提交，可在顶部进度栏查看进度或取消',
        onSettled: () => {
          void loadDetailAndPreview()
        }
      })
    } finally {
      setUploadLoading(false)
    }
  }

  async function triggerSegmentCompleted() {
    setTriggerEventLoading(true)

    try {
      await submitJob(`/record-tasks/${id}/trigger-segment-completed`, undefined, {
        successMessage: '事件脚本已在后台执行',
        onSettled: () => {
          void loadDetailAndPreview()
        }
      })
    } finally {
      setTriggerEventLoading(false)
    }
  }

  function handleBack() {
    if (window.history.length > 1) {
      window.history.back()
    } else {
      void navigate({ to: '/record-tasks' })
    }
  }

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='分片任务详情'
        actions={
          <>
            <Button variant='outline' onClick={handleBack}>
              <ArrowLeft className='size-4' />
              返回
            </Button>
            <Button variant='outline' disabled={loading} onClick={() => void loadDetailAndPreview()}>
              <RefreshCw className={cn('size-4', loading && 'animate-spin')} />
              刷新
            </Button>
            {canTriggerSegmentCompleted && (
              <Button
                variant='outline'
                disabled={triggerEventLoading}
                onClick={() => void triggerSegmentCompleted()}
              >
                {triggerEventLoading ? (
                  <Loader2 className='size-4 animate-spin' />
                ) : (
                  <Zap className='size-4' />
                )}
                触发完成事件
              </Button>
            )}
            <Button
              disabled={uploadLoading}
              onClick={() => void uploadTaskArtifacts()}
            >
              {uploadLoading ? (
                <Loader2 className='size-4 animate-spin' />
              ) : (
                <Upload className='size-4' />
              )}
              上传文件
            </Button>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadDetailAndPreview()}
          retrying={loading}
        />
      )}

      {loading && !detail ? (
        <div className='grid gap-5 xl:grid-cols-3'>
          <div className='min-w-0 space-y-5 xl:col-span-2'>
            <Skeleton className='h-[380px] w-full rounded-xl' />
            <Skeleton className='h-48 w-full rounded-xl' />
          </div>
          <div className='min-w-0 space-y-5'>
            <Skeleton className='h-80 w-full rounded-xl' />
            <Skeleton className='h-80 w-full rounded-xl' />
          </div>
        </div>
      ) : detail ? (
        <div className='grid items-start gap-5 xl:grid-cols-3'>
          <div className='min-w-0 space-y-5 xl:col-span-2'>
            <Card className='gap-0 overflow-hidden py-0'>
              <div className='flex flex-wrap items-center justify-between gap-2 border-b px-4 py-3'>
                <div className='flex items-center gap-2'>
                  <CardTitle className='text-sm font-semibold'>视频预览</CardTitle>
                  <StatusBadge
                    size='sm'
                    context='task'
                    status={detail.task.status}
                    label={taskStatusLabelMap[detail.task.status]}
                  />
                </div>
                <div className='flex flex-wrap items-center gap-1.5'>
                  {previewUrl && !previewLoading && (
                    <Button
                      size='sm'
                      variant={showDanmaku ? 'default' : 'outline'}
                      disabled={danmakuLoading}
                      onClick={() => void toggleDanmaku()}
                    >
                      {danmakuLoading && <Loader2 className='size-3.5 animate-spin' />}
                      {danmakuLoading ? '加载弹幕中…' : showDanmaku ? '关闭弹幕' : '弹幕回放'}
                    </Button>
                  )}
                  {canManualTranscode && (
                    <Button
                      size='sm'
                      variant='outline'
                      disabled={manualTranscodeLoading}
                      onClick={() => void startManualTranscode()}
                    >
                      {manualTranscodeLoading && <Loader2 className='size-3.5 animate-spin' />}
                      手动转码
                    </Button>
                  )}
                </div>
              </div>
              <div className='bg-muted/20 p-3 sm:p-4'>
                {previewLoading ? (
                  <div className='grid aspect-video min-h-[220px] place-items-center rounded-lg border border-dashed bg-card text-sm text-muted-foreground'>
                    正在准备预览资源…
                  </div>
                ) : previewUrl ? (
                  <DanmakuPlayer
                    videoSrc={previewUrl}
                    danmakuEvents={danmakuEvents}
                    showDanmaku={showDanmaku}
                  />
                ) : (
                  <div className='grid aspect-video min-h-[220px] place-items-center rounded-lg border border-dashed bg-card px-6 text-center text-sm text-muted-foreground'>
                    {previewMessage || '当前没有可预览的视频。'}
                  </div>
                )}
              </div>
            </Card>

            <Card className='gap-0 overflow-hidden py-0'>
              <div className='flex items-center justify-between border-b px-4 py-3'>
                <CardTitle className='text-sm font-semibold'>关联日志</CardTitle>
                <span className='text-xs text-muted-foreground'>{detail.logs.length} 条</span>
              </div>
              <div className='hidden overflow-x-auto sm:block'>
                <Table className='w-full min-w-[600px] table-fixed'>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='w-[76px] ps-4'>级别</TableHead>
                      <TableHead className='w-[104px]'>分类</TableHead>
                      <TableHead className='w-[27%]'>消息</TableHead>
                      <TableHead className='w-[39%]'>详情</TableHead>
                      <TableHead className='w-[150px] pe-4'>时间</TableHead>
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
              <div className='divide-y sm:hidden'>
                {detail.logs.length === 0 ? (
                  <div className='px-4 py-8 text-center text-sm text-muted-foreground'>
                    暂无关联日志
                  </div>
                ) : (
                  detail.logs.map((row) => (
                    <div key={row.id} className='space-y-1.5 px-4 py-3.5'>
                      <div className='flex flex-wrap items-center gap-2'>
                        <StatusBadge
                          size='sm'
                          status={logLevelStatus(row.level)}
                          label={logLevelLabelMap[row.level]}
                        />
                        <span className='text-xs text-muted-foreground'>{row.category}</span>
                        <span className='ms-auto font-mono text-xs text-muted-foreground'>
                          {formatDate(row.createdAt)}
                        </span>
                      </div>
                      <div className='text-[13px] font-medium'>{row.message}</div>
                      {row.detail && (
                        <div className='font-mono text-xs leading-relaxed break-words text-muted-foreground'>
                          {row.detail}
                        </div>
                      )}
                    </div>
                  ))
                )}
              </div>
            </Card>
          </div>

          <div className='min-w-0 space-y-4'>
            <Card className='gap-0 overflow-hidden py-0'>
              <div className='flex items-center justify-between gap-2 border-b px-4 py-3'>
                <CardTitle className='text-sm font-semibold'>任务信息</CardTitle>
                <span className='font-mono text-xs text-muted-foreground'>
                  #{detail.task.segmentIndex} · {detail.task.id.slice(0, 8)}
                </span>
              </div>
              <dl className='grid grid-cols-2 gap-x-4 gap-y-4 p-4'>
                <Info label='直播间' className='col-span-2'>
                  <span className='font-medium'>{detail.task.liveRoomTitle}</span>
                </Info>
                <Info label='所属会话'>
                  <Link
                    to='/record-sessions/$id'
                    params={{ id: detail.task.recordSessionId }}
                    className='font-mono text-xs break-all text-primary hover:underline'
                  >
                    {detail.task.recordSessionId}
                  </Link>
                </Info>
                <Info label='房间号'>
                  <span className='font-mono text-xs'>{detail.task.roomId}</span>
                </Info>
                <Info label='画质'>{formatQualityLabel(detail.task.preferredQuality)}</Info>
                <Info label='输出格式'>{outputFormatLabelMap[detail.task.outputFormat]}</Info>
                <Info label='开始时间'>{formatDate(detail.task.startedAt)}</Info>
                <Info label='结束时间'>{formatDate(detail.task.endedAt)}</Info>
                <Info label='输出文件' className='col-span-2'>
                  <span className='font-mono text-xs break-all text-muted-foreground'>
                    {detail.task.outputFilePath || '--'}
                  </span>
                </Info>
                <Info label='后处理状态' className='col-span-2'>
                  {detail.task.postProcessStage ? (
                    <div className='space-y-1.5 rounded-lg bg-muted/50 p-3'>
                      <div className='flex items-center justify-between gap-2'>
                        <span className='text-xs font-medium'>{detail.task.postProcessStage}</span>
                        <span className='text-xs text-muted-foreground tabular-nums'>
                          {formatProgress(detail.task.postProcessProgressPercent)}
                        </span>
                      </div>
                      <div className='h-1.5 w-full overflow-hidden rounded-full bg-muted'>
                        <div
                          className='h-full rounded-full bg-primary transition-all'
                          style={{
                            width: `${Math.max(0, Math.min(100, detail.task.postProcessProgressPercent ?? 0))}%`
                          }}
                        />
                      </div>
                      {detail.task.postProcessDetail && (
                        <div className='text-xs text-muted-foreground'>
                          {detail.task.postProcessDetail}
                        </div>
                      )}
                    </div>
                  ) : (
                    <span className='text-muted-foreground'>无</span>
                  )}
                </Info>
                {detail.task.errorMessage && (
                  <Info label='错误信息' className='col-span-2'>
                    <span className='text-destructive'>{detail.task.errorMessage}</span>
                  </Info>
                )}
              </dl>
            </Card>

            <Card className='gap-0 overflow-hidden py-0'>
              <div className='border-b px-4 py-3'>
                <CardTitle className='text-sm font-semibold'>录制结果</CardTitle>
              </div>
              <dl className='grid grid-cols-2 gap-x-4 gap-y-4 p-4'>
                <Info label='视频文件' className='col-span-2'>
                  <span className='font-mono text-xs break-all text-muted-foreground'>
                    {detail.result?.filePath || '未生成'}
                  </span>
                </Info>
                {detail.result && (
                  <>
                    <Info label='视频大小'>{formatFileSize(detail.result.fileSizeBytes)}</Info>
                    <Info label='录制时长'>{formatDurationSeconds(detail.result.durationSeconds)}</Info>
                    <Info label='弹幕事件'>{detail.result.danmakuMessageCount}</Info>
                    <Info label='最终状态'>{sessionStatusLabelMap[detail.result.finalStatus]}</Info>
                    <Info label='上传状态'>{uploadStatusLabelMap[detail.result.uploadStatus]}</Info>
                    <Info label='上传后删本地'>
                      {detail.result.deletedLocalFilesAfterUpload ? '是' : '否'}
                    </Info>
                    <Info label='弹幕 XML' className='col-span-2'>
                      <span className='font-mono text-xs break-all text-muted-foreground'>
                        {detail.result.danmakuFilePath || '未生成'}
                      </span>
                    </Info>
                    {detail.result.lastUploadProvider && (
                      <Info label='上传提供方'>{detail.result.lastUploadProvider}</Info>
                    )}
                    {detail.result.lastUploadedAt && (
                      <Info label='最近上传'>{formatDate(detail.result.lastUploadedAt)}</Info>
                    )}
                    {detail.result.remoteVideoPath && (
                      <Info label='远端视频路径' className='col-span-2'>
                        <span className='font-mono text-xs break-all text-muted-foreground'>
                          {detail.result.remoteVideoPath}
                        </span>
                      </Info>
                    )}
                    {detail.result.remoteDanmakuPath && (
                      <Info label='远端弹幕路径' className='col-span-2'>
                        <span className='font-mono text-xs break-all text-muted-foreground'>
                          {detail.result.remoteDanmakuPath}
                        </span>
                      </Info>
                    )}
                    {detail.result.uploadErrorMessage && (
                      <Info label='上传错误' className='col-span-2'>
                        <span className='text-destructive'>{detail.result.uploadErrorMessage}</span>
                      </Info>
                    )}
                    <Info label='结果创建时间' className='col-span-2'>
                      {formatDate(detail.result.createdAt)}
                    </Info>
                  </>
                )}
              </dl>
            </Card>
          </div>
        </div>
      ) : null}
    </Main>
  )
}
