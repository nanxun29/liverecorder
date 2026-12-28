import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import axios from 'axios'
import { toast } from 'sonner'
import {
  AlertCircle,
  BarChart3,
  Bell,
  Calendar,
  Clock,
  MessageSquare,
  Radio,
  RefreshCw,
  Send,
  Video
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { Main } from '@/components/layout/main'
import { PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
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
import type { DailyReviewReport, PushDailyReviewRequest } from '@/types'
import { formatDate, formatDurationSeconds } from '@/lib/format'

function formatDateOnly(value: Date) {
  const year = value.getFullYear()
  const month = `${value.getMonth() + 1}`.padStart(2, '0')
  const day = `${value.getDate()}`.padStart(2, '0')
  return `${year}-${month}-${day}`
}

function defaultReviewDate() {
  const current = new Date()
  current.setDate(current.getDate() - 1)
  return formatDateOnly(current)
}

function getLocalUtcOffsetMinutes() {
  return -new Date().getTimezoneOffset()
}

export function DailyReviewsPage() {
  const navigate = useNavigate()
  const { submitJob } = useJobSubmission()

  const [loading, setLoading] = useState(false)
  const [pushing, setPushing] = useState(false)
  const [pushDialogVisible, setPushDialogVisible] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [selectedDate, setSelectedDate] = useState(defaultReviewDate)
  const [report, setReport] = useState<DailyReviewReport | null>(null)
  const [pushChannels, setPushChannels] = useState({ webhook: true, email: false })

  const maxDate = formatDateOnly(new Date())

  const loadReport = useCallback(async (date = selectedDate) => {
    setLoading(true)
    setLoadError('')

    try {
      const { data } = await apiClient.get<DailyReviewReport>('/reports/daily', {
        params: {
          date,
          utcOffsetMinutes: getLocalUtcOffsetMinutes()
        }
      })
      setReport(data)
    } catch (error) {
      setLoadError(
        axios.isAxiosError(error) && error.response?.status === 404
          ? '当前后端还没有部署回顾日报接口。请先同步更新并重启后端，再打开这个页面。'
          : getApiErrorMessage(error, '回顾日报加载失败，请稍后重试。')
      )
    } finally {
      setLoading(false)
    }
  }, [selectedDate])

  useEffect(() => {
    void loadReport(selectedDate)
  }, [loadReport, selectedDate])

  async function pushReport() {
    const channels = Object.entries(pushChannels)
      .filter(([, enabled]) => enabled)
      .map(([channel]) => channel)
    if (channels.length === 0) {
      toast.warning('请至少选择一种推送方式。')
      return
    }

    setPushing(true)
    try {
      const payload: PushDailyReviewRequest = {
        date: selectedDate,
        utcOffsetMinutes: getLocalUtcOffsetMinutes(),
        channels
      }
      // Webhook/SMTP sends can take minutes: they run in the background with progress and cancel.
      await submitJob('/reports/daily/push', payload, {
        successMessage: '日报推送已提交到后台，可在进度卡片中查看或取消。',
        onSettled: (job) => {
          const result = job.result as
            | { results?: Array<{ channel: string; success: boolean; message: string }> }
            | undefined
          const results = result?.results ?? []
          if (results.length === 0) {
            return
          }

          const summary = results.map((item) => `${item.channel}: ${item.message}`).join(' | ')
          const successCount = results.filter((item) => item.success).length
          if (successCount === results.length) {
            toast.success(summary)
          } else if (successCount > 0) {
            toast.warning(summary)
          } else {
            toast.error(summary)
          }
        }
      })

      setPushDialogVisible(false)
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

  const summaryMetrics = report
    ? [
        {
          label: '活跃直播间',
          value: report.summary.activeLiveRoomCount,
          icon: Radio
        },
        { label: '录制会话', value: report.summary.sessionCount, icon: Video },
        { label: '分片总数', value: report.summary.segmentCount, icon: BarChart3 },
        {
          label: '录制时长',
          value: formatDurationSeconds(report.summary.totalDurationSeconds),
          icon: Clock
        },
        {
          label: '警告 / 错误',
          value: `${report.summary.warningCount} / ${report.summary.errorCount}`,
          icon: Bell,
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
            <div className='relative'>
              <Calendar className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                type='date'
                value={selectedDate}
                max={maxDate}
                onChange={(event) => {
                  if (event.target.value) {
                    setSelectedDate(event.target.value)
                  }
                }}
                className='w-[164px] ps-8'
                aria-label='日报日期'
              />
            </div>
            <Button variant='outline' size='sm' className='h-9' onClick={() => void loadReport()}>
              <RefreshCw className='size-4' />
              刷新
            </Button>
            <Button size='sm' className='h-9' disabled={!report} onClick={() => setPushDialogVisible(true)}>
              <Send className='size-4' />
              推送日报
            </Button>
          </>
        }
      />

      {loadError && (
        <Alert variant='destructive'>
          <AlertCircle className='size-4' />
          <AlertTitle>加载失败</AlertTitle>
          <AlertDescription>{loadError}</AlertDescription>
        </Alert>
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
        <>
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
              ) : (
                <div className='max-h-[420px] overflow-auto'>
                  <Table>
                    <TableHeader>
                      <TableRow className='bg-muted/30 hover:bg-muted/30'>
                        <TableHead className='min-w-[200px] ps-4'>直播间</TableHead>
                        <TableHead className='w-[120px]'>平台</TableHead>
                        <TableHead className='w-[70px] text-right'>会话</TableHead>
                        <TableHead className='w-[70px] text-right'>分片</TableHead>
                        <TableHead className='w-[110px] text-right'>时长</TableHead>
                        <TableHead className='w-[110px] text-right'>弹幕</TableHead>
                        <TableHead className='w-[100px] pe-4 text-right'>告警</TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {report.rooms.map((row, index) => (
                        <TableRow key={`${row.roomId}-${index}`}>
                          <TableCell className='ps-4'>
                            <div className='text-[13px] font-medium'>
                              {row.title || row.anchorName || row.roomId}
                            </div>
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
                          <TableCell className='text-right text-xs tabular-nums'>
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
                      ))}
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
            ) : (
              <div className='max-h-[380px] overflow-auto'>
                <Table>
                  <TableHeader>
                    <TableRow className='bg-muted/30 hover:bg-muted/30'>
                      <TableHead className='w-[170px] ps-4'>热度窗口</TableHead>
                      <TableHead className='min-w-[220px]'>直播间</TableHead>
                      <TableHead className='w-[120px]'>平台</TableHead>
                      <TableHead className='w-[90px] text-right'>弹幕数</TableHead>
                      <TableHead className='w-[190px] pe-4 text-right'>操作</TableHead>
                    </TableRow>
                  </TableHeader>
                  <TableBody>
                    {report.moments.map((row, index) => (
                      <TableRow key={`${row.recordTaskId}-${row.bucketStartedAt}-${index}`}>
                        <TableCell className='ps-4 text-xs whitespace-nowrap text-muted-foreground'>
                          {formatDate(row.bucketStartedAt)}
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
        </>
      ) : null}

      <Dialog open={pushDialogVisible} onOpenChange={setPushDialogVisible}>
        <DialogContent className='sm:max-w-[400px]'>
          <DialogHeader>
            <DialogTitle>推送日报</DialogTitle>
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
            <Button variant='outline' onClick={() => setPushDialogVisible(false)}>
              取消
            </Button>
            <Button disabled={pushing} onClick={() => void pushReport()}>
              开始推送
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Main>
  )
}
