import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Link } from '@tanstack/react-router'
import { ChevronDown, RefreshCw, X } from 'lucide-react'
import apiClient, { getApiErrorMessage, isRequestCancelled } from '@/api/client'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { SearchInput } from '@/components/search-input'
import { EmptyState } from '@/components/empty-state'
import { StatusBadge } from '@/components/status-badge'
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
import type { LiveRoom, SystemLog } from '@/types'
import { logLevelLabelMap } from '@/types'
import { formatDate } from '@/lib/format'
import { cn } from '@/lib/utils'

const AUTO_REFRESH_INTERVAL_MS = 15000

const TAKE_OPTIONS = ['20', '50', '100', '200'] as const

interface LogFilters {
  liveRoomId: string
  level: string
  recordTaskId: string
  content: string
  take: string
}

const DEFAULT_FILTERS: LogFilters = {
  liveRoomId: '',
  level: 'all',
  recordTaskId: '',
  content: '',
  take: '20'
}

const CATEGORY_LABEL_PATTERNS: Array<[RegExp, string]> = [
  [/upload|openlist|alist|s3|webdav|storage/i, '上传归档'],
  [/transcode|finaliz|ffmpeg/i, '转码封装'],
  [/danmaku/i, '弹幕录制'],
  [/poll|monitor|check|live.*status/i, '开播巡检'],
  [/record|session|segment/i, '录制任务'],
  [/recovery|repair/i, '恢复中心'],
  [/cleanup|retention/i, '保留清理'],
  [/report|daily.*review|notif|webhook|email|smtp/i, '日报与通知'],
  [/auth|oidc|sso|oauth|token|user/i, '账号认证'],
  [/setting|config/i, '系统设置'],
  [/script|automation|event/i, '自动化脚本'],
  [/media|browser/i, '录制目录']
]

function formatCategoryLabel(category: string) {
  if (!category) return '系统'
  for (const [pattern, label] of CATEGORY_LABEL_PATTERNS) {
    if (pattern.test(category)) return label
  }
  const parts = category.split('.')
  return parts[parts.length - 1] || category
}

function levelStatus(level: number) {
  if (level === 3) return 'error'
  if (level === 2) return 'warn'
  if (level === 1) return 'info'
  return 'default'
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
  const [liveRooms, setLiveRooms] = useState<LiveRoom[]>([])
  const [loadError, setLoadError] = useState('')

  const [draft, setDraft] = useState<LogFilters>(DEFAULT_FILTERS)
  const [applied, setApplied] = useState<LogFilters>(DEFAULT_FILTERS)
  const [showMoreFilters, setShowMoreFilters] = useState(false)
  const [mobileFiltersOpen, setMobileFiltersOpen] = useState(false)
  const [expandedLogIds, setExpandedLogIds] = useState<Set<string>>(new Set())

  const appliedRef = useRef<LogFilters>(DEFAULT_FILTERS)
  const requestAbortRef = useRef<AbortController | null>(null)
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

  const liveRoomOptions = useMemo(() => {
    const items = liveRooms.map((room) => {
      const displayName = room.alias || room.title || room.anchorName || room.roomId
      return {
        value: room.id,
        label: room.platformName ? `${displayName} (${room.platformName})` : displayName
      }
    })
    if (draft.liveRoomId && !items.some((item) => item.value === draft.liveRoomId)) {
      items.unshift({ value: draft.liveRoomId, label: draft.liveRoomId })
    }
    return items
  }, [liveRooms, draft.liveRoomId])

  useEffect(() => {
    let cancelled = false
    apiClient
      .get<LiveRoom[]>('/live-rooms')
      .then(({ data }) => {
        if (!cancelled && Array.isArray(data)) {
          setLiveRooms(data)
        }
      })
      .catch(() => {
        // Optional dropdown data; keep filter usable even if live rooms endpoint fails
      })
    return () => {
      cancelled = true
    }
  }, [])

  const loadLogs = useCallback(async (background = false, overrideFilters?: LogFilters) => {
    if (background && requestAbortRef.current) {
      return
    }

    requestAbortRef.current?.abort()
    const controller = new AbortController()
    requestAbortRef.current = controller

    const current = overrideFilters ?? appliedRef.current
    const isInitial = !background && logsLengthRef.current === 0
    setInitialLoading(isInitial)
    setRefreshing(!isInitial)
    if (!background) {
      setLoadError('')
    }

    try {
      const numericTake = Number(current.take)
      const { data } = await apiClient.get<SystemLog[]>('/logs', {
        params: {
          liveRoomId: current.liveRoomId.trim() || undefined,
          level: current.level !== 'all' ? Number(current.level) : undefined,
          recordTaskId: current.recordTaskId.trim() || undefined,
          content: current.content.trim() || undefined,
          take: Number.isFinite(numericTake) && numericTake > 0 ? Math.min(500, numericTake) : 20
        },
        signal: controller.signal
      })

      if (controller.signal.aborted) {
        return
      }
      setLogs((prev) => mergeLogs(prev, data))
    } catch (error) {
      if (controller.signal.aborted || isRequestCancelled(error)) {
        return
      }
      setLoadError(getApiErrorMessage(error, '系统日志加载失败，请稍后重试。'))
    } finally {
      if (requestAbortRef.current === controller) {
        requestAbortRef.current = null
        setInitialLoading(false)
        setRefreshing(false)
      }
    }
  }, [])

  useEffect(() => {
    void loadLogs(false, appliedRef.current)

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
      requestAbortRef.current?.abort()
    }
  }, [loadLogs])

  const applyFilters = (next: LogFilters = draft) => {
    appliedRef.current = next
    setApplied(next)
    void loadLogs(false, next)
  }

  const resetFilters = () => {
    setDraft(DEFAULT_FILTERS)
    applyFilters(DEFAULT_FILTERS)
  }

  const hasActiveFilters =
    applied.content.trim() !== '' ||
    applied.level !== 'all' ||
    applied.liveRoomId.trim() !== '' ||
    applied.recordTaskId.trim() !== '' ||
    applied.take !== DEFAULT_FILTERS.take

  const hasDraftFilters =
    draft.content.trim() !== '' ||
    draft.level !== 'all' ||
    draft.liveRoomId.trim() !== '' ||
    draft.recordTaskId.trim() !== '' ||
    draft.take !== DEFAULT_FILTERS.take

  const appliedTakeNum = Number(applied.take) || 20
  const totalWarnings = logs.filter((item) => item.level === 2).length
  const totalErrors = logs.filter((item) => item.level === 3).length

  const mobileFilterBadgeCount =
    (draft.level !== 'all' ? 1 : 0) +
    (draft.take !== DEFAULT_FILTERS.take ? 1 : 0) +
    (draft.liveRoomId.trim() !== '' ? 1 : 0) +
    (draft.recordTaskId.trim() !== '' ? 1 : 0)

  return (
    <Main className='space-y-4 sm:space-y-6'>
      <PageHeader
        title='系统日志'
        actions={
          <Button
            variant='outline'
            className='size-8 px-0 sm:h-9 sm:w-auto sm:px-3'
            disabled={refreshing}
            onClick={() => void loadLogs(false)}
          >
            <RefreshCw className={refreshing ? 'size-4 animate-spin' : 'size-4'} />
            <span className='sr-only sm:not-sr-only'>刷新</span>
          </Button>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadLogs(false)}
          retrying={refreshing || initialLoading}
        />
      )}

      <Card className='gap-0 overflow-hidden py-0'>
        <form
          onSubmit={(event) => {
            event.preventDefault()
            applyFilters(draft)
          }}
          className='flex flex-col gap-2.5 border-b px-3 py-2.5 sm:gap-3 sm:px-5 sm:py-4'
        >
          <div className='flex flex-col gap-2 lg:flex-row lg:items-center'>
            <div className='flex items-center gap-1.5 sm:w-full sm:flex-1 lg:max-w-sm'>
              <SearchInput
                id='log-content'
                value={draft.content}
                onChange={(value) => setDraft((prev) => ({ ...prev, content: value }))}
                onClear={() => {
                  const next = { ...draft, content: '' }
                  setDraft(next)
                  if (applied.content.trim() !== '') {
                    applyFilters(next)
                  }
                }}
                placeholder='搜索消息或详情内容（按回车筛选）'
                className='min-w-0 flex-1'
              />
              <Button
                type='button'
                variant={mobileFiltersOpen || mobileFilterBadgeCount > 0 ? 'secondary' : 'outline'}
                className='h-9 shrink-0 gap-1 px-2.5 sm:hidden'
                onClick={() => setMobileFiltersOpen((prev) => !prev)}
                aria-expanded={mobileFiltersOpen}
              >
                筛选
                {mobileFilterBadgeCount > 0 && (
                  <span className='inline-flex size-4 items-center justify-center rounded-full bg-primary text-[11px] font-semibold text-primary-foreground'>
                    {mobileFilterBadgeCount}
                  </span>
                )}
                <ChevronDown
                  className={cn('size-3.5 transition-transform', mobileFiltersOpen && 'rotate-180')}
                />
              </Button>
            </div>
            <div
              className={cn(
                'grid grid-cols-2 gap-2 sm:flex sm:flex-wrap sm:items-center',
                !mobileFiltersOpen && 'hidden sm:flex'
              )}
            >
              <Select
                value={draft.level}
                onValueChange={(value) => {
                  const next = { ...draft, level: value }
                  setDraft(next)
                  applyFilters(next)
                }}
              >
                <SelectTrigger className='w-full sm:w-[124px]' aria-label='日志级别'>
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
              <Select
                value={draft.take}
                onValueChange={(value) => {
                  const next = { ...draft, take: value }
                  setDraft(next)
                  applyFilters(next)
                }}
              >
                <SelectTrigger className='w-full sm:w-[124px]' aria-label='返回条数'>
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {TAKE_OPTIONS.map((option) => (
                    <SelectItem key={option} value={option}>
                      最近 {option} 条
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
              <div className='col-span-2 flex flex-wrap items-center gap-2 sm:contents'>
                <Button type='submit'>应用筛选</Button>
                {(hasDraftFilters || hasActiveFilters) && (
                  <Button
                    type='button'
                    variant='ghost'
                    className='px-2.5'
                    onClick={resetFilters}
                  >
                    重置
                    <X className='size-3.5' />
                  </Button>
                )}
                <Button
                  type='button'
                  variant='ghost'
                  className='text-muted-foreground'
                  onClick={() => setShowMoreFilters((prev) => !prev)}
                >
                  更多筛选
                  <ChevronDown
                    className={cn('size-4 transition-transform', showMoreFilters && 'rotate-180')}
                  />
                </Button>
              </div>
            </div>
            <MetricChips
              className={cn('lg:ms-auto', !mobileFiltersOpen && 'hidden sm:flex')}
              items={[
                { label: '日志', value: logs.length },
                { label: '警告', value: totalWarnings, tone: 'amber' },
                { label: '错误', value: totalErrors, tone: 'red' }
              ]}
            />
          </div>

          {showMoreFilters && (
            <div className='grid gap-3 rounded-xl border bg-muted/30 p-3 sm:grid-cols-2'>
              <div className='grid gap-1.5'>
                <Label htmlFor='log-live-room-id' className='text-xs text-muted-foreground'>
                  直播间
                </Label>
                <Select
                  value={draft.liveRoomId || 'all'}
                  onValueChange={(value) => {
                    const next = { ...draft, liveRoomId: value === 'all' ? '' : value }
                    setDraft(next)
                    applyFilters(next)
                  }}
                >
                  <SelectTrigger
                    id='log-live-room-id'
                    className='w-full bg-background'
                    aria-label='按直播间筛选'
                  >
                    <SelectValue placeholder='全部直播间' />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value='all'>全部直播间</SelectItem>
                    {liveRoomOptions.map((option) => (
                      <SelectItem key={option.value} value={option.value}>
                        {option.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <div className='grid gap-1.5'>
                <Label htmlFor='log-task-id' className='text-xs text-muted-foreground'>
                  任务 ID
                </Label>
                <Input
                  id='log-task-id'
                  value={draft.recordTaskId}
                  onChange={(event) =>
                    setDraft((prev) => ({ ...prev, recordTaskId: event.target.value }))
                  }
                  placeholder='按分片任务 ID 精确过滤'
                  className='bg-background'
                />
              </div>
            </div>
          )}
        </form>

        {initialLoading && logs.length === 0 ? (
          <div className='space-y-3 p-4'>
            {Array.from({ length: 8 }).map((_, index) => (
              <div key={index} className='h-10 animate-pulse rounded-lg bg-muted' />
            ))}
          </div>
        ) : logs.length === 0 ? (
          <div className='p-4'>
            <EmptyState
              title={hasActiveFilters ? '没有匹配的日志' : '暂无日志'}
              actionText={hasActiveFilters ? '清除筛选' : undefined}
              onAction={hasActiveFilters ? resetFilters : undefined}
            />
          </div>
        ) : (
          <>
            <div className='divide-y'>
              {logs.map((row) => {
                const categoryLabel = formatCategoryLabel(row.category)
                const isExpanded = expandedLogIds.has(row.id)
                return (
                  <article
                    key={row.id}
                    className='grid gap-1.5 px-4 py-4 text-sm transition-colors hover:bg-muted/30 sm:grid-cols-[152px_74px_96px_minmax(0,1fr)] sm:items-start sm:gap-3'
                  >
                    <div className='flex flex-wrap items-center gap-2 sm:hidden'>
                      <time className='font-mono text-xs leading-5 text-muted-foreground tabular-nums'>
                        {formatDate(row.createdAt)}
                      </time>
                      <StatusBadge
                        size='sm'
                        status={levelStatus(row.level)}
                        label={logLevelLabelMap[row.level]}
                      />
                      <span className='text-xs text-muted-foreground' title={row.category}>
                        {categoryLabel}
                      </span>
                    </div>
                    <time className='hidden font-mono text-xs leading-5 text-muted-foreground tabular-nums sm:block sm:whitespace-nowrap'>
                      {formatDate(row.createdAt)}
                    </time>
                    <div className='hidden sm:block'>
                      <StatusBadge
                        size='sm'
                        status={levelStatus(row.level)}
                        label={logLevelLabelMap[row.level]}
                      />
                    </div>
                    <div
                      className='hidden text-xs leading-5 text-muted-foreground sm:block sm:truncate'
                      title={row.category}
                    >
                      {categoryLabel}
                    </div>
                    <div className='min-w-0'>
                      <div className='flex flex-wrap items-baseline gap-x-2 gap-y-1'>
                        <span className='leading-relaxed break-words text-[13px] font-medium'>
                          {row.message}
                        </span>
                        {row.recordTaskId && (
                          <Link
                            to='/record-tasks/$id'
                            params={{ id: row.recordTaskId }}
                            className='font-mono text-xs text-primary hover:underline'
                          >
                            分片 {row.recordTaskId.slice(0, 8)}
                          </Link>
                        )}
                        {!row.recordTaskId && row.recordSessionId && (
                          <Link
                            to='/record-sessions/$id'
                            params={{ id: row.recordSessionId }}
                            className='font-mono text-xs text-primary hover:underline'
                          >
                            会话 {row.recordSessionId.slice(0, 8)}
                          </Link>
                        )}
                      </div>
                      {row.detail && (
                        <div className='mt-1.5'>
                          {isExpanded ? (
                            <>
                              <pre className='max-h-48 overflow-auto rounded-lg bg-muted/50 px-3 py-2 font-mono text-xs leading-relaxed break-all whitespace-pre-wrap text-muted-foreground'>
                                {row.detail}
                              </pre>
                              <button
                                type='button'
                                className='mt-1 inline-flex items-center gap-1 text-xs font-medium text-muted-foreground transition-colors hover:text-foreground'
                                onClick={() =>
                                  setExpandedLogIds((prev) => {
                                    const next = new Set(prev)
                                    next.delete(row.id)
                                    return next
                                  })
                                }
                              >
                                <ChevronDown className='size-3.5 rotate-180' />
                                收起详情
                              </button>
                            </>
                          ) : (
                            <button
                              type='button'
                              title={row.detail}
                              className='group flex w-full items-center gap-1.5 text-start text-xs text-muted-foreground transition-colors hover:text-foreground'
                              onClick={() =>
                                setExpandedLogIds((prev) => new Set(prev).add(row.id))
                              }
                            >
                              <span className='min-w-0 flex-1 truncate font-mono'>{row.detail}</span>
                              <span className='inline-flex shrink-0 items-center gap-0.5 text-[11px] font-medium text-primary/80 group-hover:text-primary'>
                                展开详情
                                <ChevronDown className='size-3' />
                              </span>
                            </button>
                          )}
                        </div>
                      )}
                    </div>
                  </article>
                )
              })}
            </div>
            {logs.length >= appliedTakeNum && (
              <div className='border-t bg-muted/20 px-5 py-2.5 text-center text-xs text-muted-foreground'>
                已展示最近 {appliedTakeNum} 条日志，可在上方调整“返回条数”查看更多。
              </div>
            )}
          </>
        )}
      </Card>
    </Main>
  )
}
