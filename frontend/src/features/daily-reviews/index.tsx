import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import axios from 'axios'
import { toast } from 'sonner'
import {
  AlertTriangle,
  ChevronLeft,
  ChevronRight,
  Clock,
  Film,
  Loader2,
  MessageSquare,
  Radio,
  RefreshCw,
  Send,
  Video
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { useIsMobile } from '@/hooks/use-mobile'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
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
import type { DailyReviewReport, PushDailyReviewRequest } from '@/types'
import { formatDate, formatDurationSeconds } from '@/lib/format'
import { cn } from '@/lib/utils'

function formatDateOnly(value: Date) {
  const year = value.getFullYear()
  const month = `${value.getMonth() + 1}`.padStart(2, '0')
  const day = `${value.getDate()}`.padStart(2, '0')
  return `${year}-${month}-${day}`
}

function shiftDateOnly(dateStr: string, deltaDays: number) {
  const [y, m, d] = dateStr.split('-').map(Number)
  if (!y || !m || !d) return dateStr
  const dt = new Date(y, m - 1, d)
  dt.setDate(dt.getDate() + deltaDays)
  return formatDateOnly(dt)
}

function defaultReviewDate() {
  const current = new Date()
  current.setDate(current.getDate() - 1)
  return formatDateOnly(current)
}

function getLocalUtcOffsetMinutes() {
  return -new Date().getTimezoneOffset()
}

function formatTimeRange(start?: string, end?: string) {
  if (!start) return '--'
  const startDate = new Date(start)
  if (Number.isNaN(startDate.getTime())) return '--'
  const pad = (n: number) => String(n).padStart(2, '0')
  const startHm = `${pad(startDate.getHours())}:${pad(startDate.getMinutes())}`
  const md = `${pad(startDate.getMonth() + 1)}-${pad(startDate.getDate())}`
  if (!end) return `${md} ${startHm}`
  const endDate = new Date(end)
  if (Number.isNaN(endDate.getTime())) return `${md} ${startHm}`
  const endHm = `${pad(endDate.getHours())}:${pad(endDate.getMinutes())}`
  return `${md} ${startHm}–${endHm}`
}

export function DailyReviewsPage() {
  const navigate = useNavigate()
  const { submitJob } = useJobSubmission()
  const isMobile = useIsMobile()
  const requestRef = useRef<AbortController | null>(null)

  const [loading, setLoading] = useState(false)
  const [pushing, setPushing] = useState(false)
  const [pushDialogVisible, setPushDialogVisible] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [selectedDate, setSelectedDate] = useState(defaultReviewDate)
  const [report, setReport] = useState<DailyReviewReport | null>(null)
  const [pushChannels, setPushChannels] = useState({ webhook: true, email: false })

  const maxDate = formatDateOnly(new Date())

  const loadReport = useCallback(async (date = selectedDate) => {
    requestRef.current?.abort()
    const controller = new AbortController()
    requestRef.current = controller

    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<DailyReviewReport>('/reports/daily', {
        params: {
          date,
          utcOffsetMinutes: getLocalUtcOffsetMinutes()
        },
        signal: controller.signal
      })
      if (controller.signal.aborted) return
      setReport(data)
    } catch (error) {
      if (controller.signal.aborted) return
      setReport(null)
      setLoadError(
        axios.isAxiosError(error) && error.response?.status === 404
          ? '未获取到该日期的回顾日报，请确认服务已开启日报功能。'
          : getApiErrorMessage(error, '回顾日报加载失败，请稍后重试。')
      )
    } finally {
      if (requestRef.current === controller) {
        requestRef.current = null
        setLoading(false)
      }
    }
  }, [selectedDate])

  useEffect(() => {
    void loadReport(selectedDate)
    return () => {
      requestRef.current?.abort()
    }
  }, [loadReport, selectedDate])

  async function pushReport() {
    const channels = Object.entries(pushChannels)
      .filter(([, enabled]) => enabled)
      .map(([channel]) => channel)
    if (channels.length === 0) {
      toast.warning('请至少选择一种推送方式')
      return
    }

    setPushing(true)
    try {
      const payload: PushDailyReviewRequest = {
        date: selectedDate,
        utcOffsetMinutes: getLocalUtcOffsetMinutes(),
        channels
      }
      const job = await submitJob('/reports/daily/push', payload, {
        successMessage: '日报推送已提交，可在顶部进度栏查看或取消',
        onSettled: (settledJob) => {
          if (settledJob.status !== 'succeeded') {
            return
          }
          const result = settledJob.result as
            | { results?: Array<{ channel: string; success: boolean; message: string }> }
            | undefined
          const results = result?.results ?? []
          if (results.length === 0) {
            return
          }

          const successCount = results.filter((item) => item.success).length
          if (successCount < results.length) {
            const summary = results.map((item) => `${item.channel}: ${item.message}`).join(' | ')
            if (successCount > 0) {
              toast.warning(summary)
            } else {
              toast.error(summary)
            }
          }
        }
      })

      if (job) {
        setPushDialogVisible(false)
      }
    } finally {
      setPushing(false)
    }
  }

  function openSession(recordSessionId: string) {
    void navigate({ to: '/record-sessions/$id', params: { id: recordSessionId } })
  }

  function openTask(recordTaskId: string) {
    void navigate({ to: '/record-tasks/$id', params: { id: recordTaskId } })
  }

  function openLiveRoom(keyword: string) {
    void navigate({ to: '/live-rooms', search: { q: keyword } })
  }

  function stepDate(deltaDays: number) {
    const next = shiftDateOnly(selectedDate, deltaDays)
    if (next <= maxDate) {
      setSelectedDate(next)
    }
  }

  const summaryMetrics = report
    ? [
        {
          label: '活跃直播间',
          value: report.summary.activeLiveRoomCount,
          icon: Radio
        },
        { label: '录制会话', value: report.summary.sessionCount, icon: Video },
        { label: '分片总数', value: report.summary.segmentCount, icon: Film },
        {
          label: '录制时长',
          value: formatDurationSeconds(report.summary.totalDurationSeconds),
          icon: Clock
        },
        {
          label: '警告 / 错误',
          value: `${report.summary.warningCount} / ${report.summary.errorCount}`,
          icon: AlertTriangle,
          tone: report.summary.errorCount > 0 ? 'text-destructive' : undefined
        },
        { label: '弹幕事件', value: report.summary.totalDanmakuCount, icon: MessageSquare }
      ]
    : []

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='回顾日报'
        actions={
          <>
            <div className='flex items-center gap-1'>
              <Tooltip>
                <TooltipTrigger asChild>
                  <Button
                    variant='outline'
                    size='icon'
                    aria-label='前一天'
                    onClick={() => stepDate(-1)}
                  >
                    <ChevronLeft className='size-4' />
                  </Button>
                </TooltipTrigger>
                <TooltipContent>前一天</TooltipContent>
              </Tooltip>
              <Input
                type='date'
                value={selectedDate}
                max={maxDate}
                onChange={(event) => {
                  if (event.target.value) {
                    setSelectedDate(event.target.value)
                  }
                }}
                className='w-[146px]'
                aria-label='日报日期'
              />
              <Tooltip>
                <TooltipTrigger asChild>
                  <Button
                    variant='outline'
                    size='icon'
                    aria-label='后一天'
                    disabled={selectedDate >= maxDate}
                    onClick={() => stepDate(1)}
                  >
                    <ChevronRight className='size-4' />
                  </Button>
                </TooltipTrigger>
                <TooltipContent>后一天</TooltipContent>
              </Tooltip>
              {selectedDate !== maxDate && (
                <Button
                  variant='ghost'
                  className='px-2.5 text-muted-foreground'
                  onClick={() => setSelectedDate(maxDate)}
                >
                  今天
                </Button>
              )}
            </div>
            <div className='flex items-center gap-2'>
              <Button variant='outline' disabled={loading} onClick={() => void loadReport()}>
                <RefreshCw className={cn('size-4', loading && 'animate-spin')} />
                刷新
              </Button>
              <Button disabled={!report || loading} onClick={() => setPushDialogVisible(true)}>
                <Send className='size-4' />
                推送日报
              </Button>
            </div>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadReport()}
          retrying={loading}
        />
      )}

      {loading && !report ? (
        <div className='grid gap-4'>
          <Skeleton className='h-32 w-full rounded-xl' />
          <div className='grid gap-4 lg:grid-cols-5'>
            <Skeleton className='h-72 rounded-xl lg:col-span-3' />
            <Skeleton className='h-72 rounded-xl lg:col-span-2' />
          </div>
          <Skeleton className='h-56 w-full rounded-xl' />
        </div>
      ) : report ? (
        <div className={cn('space-y-6 transition-opacity', loading && 'opacity-60')}>
          <Card className='gap-0 overflow-hidden py-0'>
            <div className='grid grid-cols-2 gap-px bg-border sm:grid-cols-3 lg:grid-cols-6'>
              {summaryMetrics.map((metric) => (
                <div key={metric.label} className='bg-card px-4 py-4'>
                  <div className='flex items-center gap-1.5 text-xs text-muted-foreground'>
                    <metric.icon className='size-3.5' />
                    {metric.label}
                  </div>
                  <div
                    className={`mt-2 text-xl font-semibold tracking-tight tabular-nums ${metric.tone ?? ''}`}
                  >
                    {metric.value}
                  </div>
                </div>
              ))}
            </div>
          </Card>

          <div className='grid items-start gap-4 lg:grid-cols-5'>
            <Card className='gap-0 overflow-hidden py-0 lg:col-span-3'>
              <div className='flex items-center justify-between border-b px-4 py-3'>
                <CardTitle className='text-sm font-semibold'>直播间汇总</CardTitle>
                <span className='text-xs text-muted-foreground'>{report.rooms.length} 个直播间</span>
              </div>
              {report.rooms.length === 0 ? (
                <div className='p-4'>
                  <EmptyState title='当日暂无直播间记录' />
                </div>
              ) : isMobile ? (
                <div className='divide-y' data-testid='daily-rooms-mobile-cards'>
                  {report.rooms.map((row, index) => {
                    const roomLabel = row.title || row.anchorName || row.roomId
                    return (
                      <article key={`${row.roomId}-${index}`} className='space-y-2.5 p-4'>
                        <div className='flex items-start justify-between gap-2'>
                          <div className='min-w-0'>
                            <button
                              type='button'
                              className='text-left text-sm font-semibold leading-snug hover:text-primary hover:underline'
                              onClick={() => openLiveRoom(roomLabel)}
                            >
                              {roomLabel}
                            </button>
                            <div className='mt-0.5 text-xs text-muted-foreground'>
                              {row.anchorName || row.roomId}
                            </div>
                          </div>
                          <PlatformMark name={row.platformName} />
                        </div>
                        <div className='grid grid-cols-3 gap-2 rounded-lg bg-muted/40 p-2.5 text-xs tabular-nums'>
                          <div>
                            <div className='text-[11px] text-muted-foreground'>时长</div>
                            <div className='mt-0.5 font-medium'>
                              {formatDurationSeconds(row.totalDurationSeconds)}
                            </div>
                          </div>
                          <div>
                            <div className='text-[11px] text-muted-foreground'>会话 / 分片</div>
                            <div className='mt-0.5 font-medium'>
                              {row.sessionCount} / {row.segmentCount}
                            </div>
                          </div>
                          <div>
                            <div className='text-[11px] text-muted-foreground'>弹幕 · 告警</div>
                            <div className='mt-0.5 font-medium'>
                              {row.danmakuCount} ·{' '}
                              <span className={row.errorCount > 0 ? 'text-destructive' : undefined}>
                                {row.warningCount}/{row.errorCount}
                              </span>
                            </div>
                          </div>
                        </div>
                      </article>
                    )
                  })}
                </div>
              ) : (
                <div className='max-h-[420px] overflow-auto'>
                  <Table>
                    <TableHeader>
                      <TableRow className='bg-muted/30 hover:bg-muted/30'>
                        <TableHead className='min-w-[200px] ps-4'>直播间</TableHead>
                        <TableHead className='w-[116px]'>平台</TableHead>
                        <TableHead className='w-[66px] text-right'>会话</TableHead>
                        <TableHead className='w-[66px] text-right'>分片</TableHead>
                        <TableHead className='w-[120px] text-right'>时长</TableHead>
                        <TableHead className='w-[96px] text-right'>弹幕</TableHead>
                        <TableHead className='w-[92px] pe-4 text-right'>告警</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {report.rooms.map((row, index) => {
                        const roomLabel = row.title || row.anchorName || row.roomId
                        return (
                          <TableRow key={`${row.roomId}-${index}`}>
                            <TableCell className='ps-4'>
                              <button
                                type='button'
                                className='text-left text-[13px] font-medium hover:text-primary hover:underline'
                                onClick={() => openLiveRoom(roomLabel)}
                              >
                                {roomLabel}
                              </button>
                              <div className='mt-0.5 text-xs text-muted-foreground'>
                                {row.anchorName || row.roomId}
                              </div>
                            </TableCell>
                            <TableCell>
                              <PlatformMark name={row.platformName} />
                            </TableCell>
                            <TableCell className='text-right text-xs tabular-nums'>
                              {row.sessionCount}
                            </TableCell>
                            <TableCell className='text-right text-xs tabular-nums'>
                              {row.segmentCount}
                            </TableCell>
                            <TableCell className='text-right text-xs whitespace-nowrap tabular-nums'>
                              {formatDurationSeconds(row.totalDurationSeconds)}
                            </TableCell>
                            <TableCell className='text-right text-xs tabular-nums'>
                              {row.danmakuCount}
                            </TableCell>
                            <TableCell className='pe-4 text-right text-xs tabular-nums'>
                              <span className={row.errorCount > 0 ? 'text-destructive' : undefined}>
                                {row.warningCount} / {row.errorCount}
                              </span>
                            </TableCell>
                          </TableRow>
                        )
                      })}
                    </TableBody>
                  </Table>
                </div>
              )}
            </Card>

            <Card className='gap-0 overflow-hidden py-0 lg:col-span-2'>
              <div className='flex items-center justify-between border-b px-4 py-3'>
                <CardTitle className='text-sm font-semibold'>重点会话</CardTitle>
                <span className='text-xs text-muted-foreground'>{report.highlights.length} 条</span>
              </div>
              {report.highlights.length === 0 ? (
                <div className='p-4'>
                  <EmptyState title='暂无重点会话' />
                </div>
              ) : (
                <div className='divide-y'>
                  {report.highlights.map((item) => (
                    <section key={item.key} className='space-y-2.5 p-4'>
                      <div className='flex items-start justify-between gap-2'>
                        <div className='min-w-0'>
                          <div className='text-xs font-medium text-primary'>{item.label}</div>
                          <div className='mt-0.5 truncate text-sm font-semibold'>
                            {item.liveRoomTitle}
                          </div>
                          <div className='mt-1 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-muted-foreground'>
                            <PlatformMark name={item.platformName} showLabel={false} />
                            <span>{item.roomId}</span>
                            <span>{formatDurationSeconds(item.durationSeconds)}</span>
                            <span>{formatDate(item.startedAt || item.endedAt)}</span>
                          </div>
                        </div>
                        <Button
                          size='sm'
                          variant='outline'
                          className='shrink-0'
                          onClick={() => openSession(item.recordSessionId)}
                        >
                          查看会话
                        </Button>
                      </div>
                      {item.summary && (
                        <p className='text-xs leading-relaxed text-muted-foreground'>{item.summary}</p>
                      )}
                      <div className='flex flex-wrap gap-x-3 gap-y-1 text-xs text-muted-foreground'>
                        <span>分片 {item.segmentCount}</span>
                        <span>弹幕 {item.danmakuCount}</span>
                        <span>警告 {item.warningCount}</span>
                        <span className={item.errorCount > 0 ? 'text-destructive' : undefined}>
                          错误 {item.errorCount}
                        </span>
                      </div>
                    </section>
                  ))}
                </div>
              )}
            </Card>
          </div>

          <Card className='gap-0 overflow-hidden py-0'>
            <div className='flex items-center justify-between border-b px-4 py-3'>
              <CardTitle className='text-sm font-semibold'>热点时刻</CardTitle>
              <span className='text-xs text-muted-foreground'>{report.moments.length} 个时段</span>
            </div>
            {report.moments.length === 0 ? (
              <div className='p-4'>
                <EmptyState title='暂无热点时刻' />
              </div>
            ) : isMobile ? (
              <div className='divide-y' data-testid='daily-moments-mobile-cards'>
                {report.moments.map((row, index) => (
                  <article
                    key={`${row.recordTaskId}-${row.bucketStartedAt}-${index}`}
                    className='space-y-2.5 p-4'
                  >
                    <div className='flex items-center justify-between gap-2 text-xs tabular-nums'>
                      <span className='font-mono text-muted-foreground'>
                        {formatTimeRange(row.bucketStartedAt, row.bucketEndedAt)}
                      </span>
                      <span className='rounded-full bg-primary/10 px-2 py-0.5 font-medium text-primary'>
                        {row.danmakuCount} 条弹幕
                      </span>
                    </div>
                    <div className='flex items-start justify-between gap-2'>
                      <div className='min-w-0'>
                        <div className='truncate text-sm font-medium'>{row.liveRoomTitle}</div>
                        <div className='mt-0.5 text-xs text-muted-foreground'>
                          分片 #{row.segmentIndex}
                        </div>
                      </div>
                      <PlatformMark name={row.platformName} />
                    </div>
                    <div className='flex items-center gap-2 pt-1'>
                      <Button
                        size='sm'
                        variant='outline'
                        className='flex-1'
                        onClick={() => openSession(row.recordSessionId)}
                      >
                        查看会话
                      </Button>
                      <Button
                        size='sm'
                        variant='ghost'
                        className='flex-1'
                        onClick={() => openTask(row.recordTaskId)}
                      >
                        查看分片
                      </Button>
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              <div className='max-h-[380px] overflow-auto'>
                <Table>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='w-[190px] ps-4'>热度窗口</TableHead>
                      <TableHead className='min-w-[220px]'>直播间</TableHead>
                      <TableHead className='w-[120px]'>平台</TableHead>
                      <TableHead className='w-[90px] text-right'>弹幕数</TableHead>
                      <TableHead className='w-[190px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {report.moments.map((row, index) => (
                      <TableRow key={`${row.recordTaskId}-${row.bucketStartedAt}-${index}`}>
                        <TableCell className='ps-4 text-xs whitespace-nowrap text-muted-foreground tabular-nums'>
                          {formatTimeRange(row.bucketStartedAt, row.bucketEndedAt)}
                        </TableCell>
                        <TableCell>
                          <div className='text-[13px] font-medium'>{row.liveRoomTitle}</div>
                          <div className='mt-0.5 text-xs text-muted-foreground'>
                            分片 #{row.segmentIndex}
                          </div>
                        </TableCell>
                        <TableCell>
                          <PlatformMark name={row.platformName} />
                        </TableCell>
                        <TableCell className='text-right text-xs font-medium tabular-nums'>
                          {row.danmakuCount}
                        </TableCell>
                        <TableCell className='pe-4'>
                          <div className='flex items-center justify-end gap-1.5'>
                            <Button
                              size='sm'
                              variant='outline'
                              onClick={() => openSession(row.recordSessionId)}
                            >
                              查看会话
                            </Button>
                            <Button size='sm' variant='ghost' onClick={() => openTask(row.recordTaskId)}>
                              查看分片
                            </Button>
                          </div>
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </div>
            )}
          </Card>
        </div>
      ) : null}

      <Dialog open={pushDialogVisible} onOpenChange={setPushDialogVisible}>
        <DialogContent className='sm:max-w-[400px]'>
          <DialogHeader>
            <DialogTitle>推送日报</DialogTitle>
            <DialogDescription>将 {selectedDate} 的录制回顾日报发送到以下渠道。</DialogDescription>
          </DialogHeader>
          <div className='grid gap-2'>
            {[
              { key: 'webhook' as const, label: 'Webhook' },
              { key: 'email' as const, label: '邮件' }
            ].map((channel) => (
              <label
                key={channel.key}
                className='flex cursor-pointer items-center gap-2.5 rounded-lg border px-3 py-2.5 text-sm transition-colors hover:bg-muted/40'
              >
                <Checkbox
                  checked={pushChannels[channel.key]}
                  onCheckedChange={(checked) =>
                    setPushChannels((current) => ({
                      ...current,
                      [channel.key]: checked === true
                    }))
                  }
                />
                {channel.label}
              </label>
            ))}
          </div>
          <DialogFooter>
            <Button variant='outline' disabled={pushing} onClick={() => setPushDialogVisible(false)}>
              取消
            </Button>
            <Button disabled={pushing} onClick={() => void pushReport()}>
              {pushing && <Loader2 className='size-4 animate-spin' />}
              开始推送
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Main>
  )
}
