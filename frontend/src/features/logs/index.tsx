import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { AlertCircle, ChevronDown, RefreshCw, Search } from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { StatusBadge } from '@/components/status-badge'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import type { SystemLog } from '@/types'
import { logLevelLabelMap } from '@/types'
import { formatDate } from '@/lib/format'

const AUTO_REFRESH_INTERVAL_MS = 15000

function levelStatus(level: number) {
  if (level === 3) return 'error'
  if (level === 2) return 'warn'
  return 'info'
}

function mergeLogs(previousLogs: SystemLog[], nextLogs: SystemLog[]) {
  const previousById = new Map(previousLogs.map((item) => [item.id, item]))
  return nextLogs.map((item) => {
    const previous = previousById.get(item.id)
    return previous && JSON.stringify(previous) === JSON.stringify(item) ? previous : item
  })
}

export function LogsPage() {
  const [initialLoading, setInitialLoading] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  const [logs, setLogs] = useState<SystemLog[]>([])
  const [loadError, setLoadError] = useState('')

  const [liveRoomId, setLiveRoomId] = useState('')
  const [level, setLevel] = useState('all')
  const [recordTaskId, setRecordTaskId] = useState('')
  const [content, setContent] = useState('')
  const [take, setTake] = useState('20')
  const [showMoreFilters, setShowMoreFilters] = useState(false)
  const [expandedLogIds, setExpandedLogIds] = useState<Set<string>>(new Set())

  const filtersRef = useRef({ liveRoomId, level, recordTaskId, content, take })
  filtersRef.current = { liveRoomId, level, recordTaskId, content, take }
  const requestInFlight = useRef(false)
  const logsLengthRef = useRef(0)
  logsLengthRef.current = logs.length

  const logLevelOptions = useMemo(
    () =>
      Object.entries(logLevelLabelMap).map(([value, label]) => ({
        value: String(value),
        label
      })),
    []
  )

  const loadLogs = useCallback(async (background = false) => {
    if (requestInFlight.current) {
      return
    }

    requestInFlight.current = true
    const isInitial = !background && logsLengthRef.current === 0
    setInitialLoading(isInitial)
    setRefreshing(!isInitial)
    if (!background) {
      setLoadError('')
    }

    try {
      const current = filtersRef.current
      const numericTake = Number(current.take)
      const { data } = await apiClient.get<SystemLog[]>('/logs', {
        params: {
          liveRoomId: current.liveRoomId || undefined,
          level: current.level !== 'all' ? Number(current.level) : undefined,
          recordTaskId: current.recordTaskId || undefined,
          content: current.content || undefined,
          take: Number.isFinite(numericTake) && numericTake > 0 ? Math.min(500, numericTake) : 20
        }
      })

      setLogs((prev) => mergeLogs(prev, data))
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '系统日志加载失败，请稍后重试。'))
    } finally {
      requestInFlight.current = false
      setInitialLoading(false)
      setRefreshing(false)
    }
  }, [])

  useEffect(() => {
    void loadLogs()

    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') {
        void loadLogs(true)
      }
    }, AUTO_REFRESH_INTERVAL_MS)

    const handleVisibilityChange = () => {
      if (document.visibilityState === 'visible') {
        void loadLogs(true)
      }
    }
    document.addEventListener('visibilitychange', handleVisibilityChange)

    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', handleVisibilityChange)
    }
  }, [loadLogs])

  const totalWarnings = logs.filter((item) => item.level === 2).length
  const totalErrors = logs.filter((item) => item.level === 3).length

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='系统日志'
        actions={
          <Button
            variant='outline'
            disabled={refreshing}
            onClick={() => void loadLogs(false)}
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

      <Card className='gap-0 overflow-hidden py-0'>
        <div className='flex flex-col gap-3 border-b px-5 py-4'>
          <div className='flex flex-col gap-2 lg:flex-row lg:items-center'>
            <div className='relative w-full flex-1 lg:max-w-sm'>
              <Search className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
              <Input
                id='log-content'
                value={content}
                onChange={(event) => setContent(event.target.value)}
                placeholder='搜索消息或详情内容'
                className='ps-8'
              />
            </div>
            <Select value={level} onValueChange={setLevel}>
              <SelectTrigger className='w-[132px]' aria-label='日志级别'>
                <SelectValue placeholder='全部级别' />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='all'>全部级别</SelectItem>
                {logLevelOptions.map((option) => (
                  <SelectItem key={option.value} value={option.value}>
                    {option.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <Button size='sm' className='h-9' onClick={() => void loadLogs(false)}>
              应用筛选
            </Button>
            <Button
              size='sm'
              variant='ghost'
              className='h-9 text-muted-foreground'
              onClick={() => setShowMoreFilters((prev) => !prev)}
            >
              更多筛选
              <ChevronDown
                className={showMoreFilters ? 'rotate-180 transition-transform' : 'transition-transform'}
              />
            </Button>
            <MetricChips
              className='lg:ms-auto'
              items={[
                { label: '日志', value: logs.length },
                { label: '警告', value: totalWarnings, tone: 'amber' },
                { label: '错误', value: totalErrors, tone: 'red' }
              ]}
            />
          </div>

          {showMoreFilters && (
            <div className='grid gap-3 rounded-xl border bg-muted/30 p-3 sm:grid-cols-3'>
              <div className='grid gap-1.5'>
                <Label htmlFor='log-live-room-id' className='text-xs text-muted-foreground'>
                  直播间 ID
                </Label>
                <Input
                  id='log-live-room-id'
                  value={liveRoomId}
                  onChange={(event) => setLiveRoomId(event.target.value)}
                  className='bg-background'
                />
              </div>
              <div className='grid gap-1.5'>
                <Label htmlFor='log-task-id' className='text-xs text-muted-foreground'>
                  任务 ID
                </Label>
                <Input
                  id='log-task-id'
                  value={recordTaskId}
                  onChange={(event) => setRecordTaskId(event.target.value)}
                  className='bg-background'
                />
              </div>
              <div className='grid gap-1.5'>
                <Label htmlFor='log-take' className='text-xs text-muted-foreground'>
                  返回条数
                </Label>
                <Input
                  id='log-take'
                  type='number'
                  min={1}
                  max={500}
                  value={take}
                  onChange={(event) => setTake(event.target.value)}
                  className='bg-background'
                />
              </div>
            </div>
          )}
        </div>

        {initialLoading && logs.length === 0 ? (
          <div className='space-y-3 p-4'>
            {Array.from({ length: 8 }).map((_, index) => (
              <div key={index} className='h-10 animate-pulse rounded-lg bg-muted' />
            ))}
          </div>
        ) : logs.length === 0 ? (
          <div className='p-4'>
            <EmptyState title='暂无日志' />
          </div>
        ) : (
          <div className='divide-y'>
            {logs.map((row) => (
              <article
                key={row.id}
                className='grid gap-1.5 px-4 py-4 text-sm transition-colors hover:bg-muted/30 sm:grid-cols-[148px_74px_108px_minmax(0,1fr)] sm:items-start sm:gap-3'
              >
                <div className='flex flex-wrap items-center gap-2 sm:hidden'>
                  <time className='font-mono text-xs leading-5 text-muted-foreground'>
                    {formatDate(row.createdAt)}
                  </time>
                  <StatusBadge
                    size='sm'
                    status={levelStatus(row.level)}
                    label={logLevelLabelMap[row.level]}
                  />
                  <span className='text-xs text-muted-foreground'>{row.category}</span>
                </div>
                <time className='hidden font-mono text-xs leading-5 text-muted-foreground sm:block sm:whitespace-nowrap'>
                  {formatDate(row.createdAt)}
                </time>
                <div className='hidden sm:block'>
                  <StatusBadge
                    size='sm'
                    status={levelStatus(row.level)}
                    label={logLevelLabelMap[row.level]}
                  />
                </div>
                <div className='hidden text-xs leading-5 text-muted-foreground sm:block sm:truncate' title={row.category}>
                  {row.category}
                </div>
                <div className='min-w-0'>
                  <div className='leading-relaxed break-words text-[13px] font-medium'>
                    {row.message}
                  </div>
                  {row.detail && (
                    <div className='mt-1'>
                      {expandedLogIds.has(row.id) ? (
                        <>
                          <pre className='max-h-48 overflow-auto rounded-lg bg-muted/50 px-3 py-2 font-mono text-xs leading-relaxed break-all whitespace-pre-wrap text-muted-foreground'>
                            {row.detail}
                          </pre>
                          <button
                            type='button'
                            className='mt-1 text-xs text-muted-foreground transition-colors hover:text-foreground'
                            onClick={() =>
                              setExpandedLogIds((prev) => {
                                const next = new Set(prev)
                                next.delete(row.id)
                                return next
                              })
                            }
                          >
                            收起详情
                          </button>
                        </>
                      ) : (
                        <button
                          type='button'
                          title={row.detail}
                          className='block w-full truncate text-start text-xs text-muted-foreground transition-colors hover:text-foreground'
                          onClick={() =>
                            setExpandedLogIds((prev) => new Set(prev).add(row.id))
                          }
                        >
                          {row.detail}
                        </button>
                      )}
                    </div>
                  )}
                </div>
              </article>
            ))}
          </div>
        )}
      </Card>
    </Main>
  )
}
