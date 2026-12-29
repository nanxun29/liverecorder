import { useCallback, useEffect, useState } from 'react'
import { Link } from '@tanstack/react-router'
import {
  ArrowRight,
  Clock,
  Film,
  Plus,
  Radio,
  RefreshCw,
  Upload
} from 'lucide-react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import type { DashboardData, DashboardRecentSession } from '@/types'
import { sessionStatusLabelMap } from '@/types'
import { Main } from '@/components/layout/main'
import { PageHeader, StatCard } from '@/components/page-header'
import { LoadErrorAlert } from '@/components/page-error-alert'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { StatusBadge } from '@/components/status-badge'
import { StorageCapacity } from '@/components/storage-capacity'
import { cn } from '@/lib/utils'
import { formatDurationSeconds as formatDuration, formatFileSize as formatDataSize, formatShortDate as formatDate, formatTimer } from '@/lib/format'

function formatRelativeHint(value?: string | null) {
  if (!value) return '暂无排队任务'
  const elapsed = Math.max(0, Date.now() - new Date(value).getTime())
  const minutes = Math.floor(elapsed / 60_000)
  if (minutes < 1) return '最早任务刚刚进入队列'
  if (minutes < 60) return `最早任务已等待 ${minutes} 分钟`
  return `最早任务已等待 ${Math.floor(minutes / 60)} 小时`
}

function sessionStatus(session: DashboardRecentSession) {
  return sessionStatusLabelMap[session.status] ?? '未知'
}

function roomInitial(session: DashboardRecentSession) {
  return session.liveRoomTitle.trim().slice(0, 1) || '播'
}

function CardHead({
  title,
  hint,
  extra
}: {
  title: string
  hint?: string
  extra?: React.ReactNode
}) {
  return (
    <div className='flex items-center justify-between gap-3 border-b px-5 py-4'>
      <div className='flex min-w-0 items-center gap-2'>
        <h3 className='text-sm font-semibold'>{title}</h3>
        {hint ? <span className='truncate text-xs text-muted-foreground'>{hint}</span> : null}
      </div>
      {extra}
    </div>
  )
}

export function DashboardPage() {
  const [loading, setLoading] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [data, setData] = useState<DashboardData | null>(null)

  const loadData = useCallback(async () => {
    setLoading(true)
    setLoadError('')
    try {
      const { data: result } = await apiClient.get<DashboardData>('/dashboard')
      setData(result)
    } catch (error) {
      setLoadError(getApiErrorMessage(error, '运行中心数据加载失败。'))
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void loadData()
  }, [loadData])

  const allActiveSessions =
    data?.recentSessions.filter((item) => [1, 2, 3].includes(item.status)) ?? []
  const activeSessions = allActiveSessions.slice(0, 5)
  const otherSessions =
    data?.recentSessions.filter((item) => ![1, 2, 3].includes(item.status)) ?? []
  const topMaxDuration = Math.max(1, ...(data?.topRooms.map((room) => room.totalDurationSeconds) ?? [1]))

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='运行中心'
        actions={
          <>
            <Button variant='outline' onClick={() => void loadData()} disabled={loading}>
              <RefreshCw className={cn(loading && 'animate-spin')} />
              刷新
            </Button>
            <Button asChild>
              <Link to='/live-rooms' search={{ action: 'create' }}>
                <Plus />
                添加直播间
              </Link>
            </Button>
          </>
        }
      />

      {loadError && (
        <LoadErrorAlert
          message={loadError}
          onRetry={() => void loadData()}
          retrying={loading}
        />
      )}

      {loading && !data && (
        <div className='space-y-4'>
          <div className='grid gap-4 sm:grid-cols-2 xl:grid-cols-4'>
            {Array.from({ length: 4 }).map((_, index) => (
              <Skeleton key={index} className='h-32 rounded-xl' />
            ))}
          </div>
          <Skeleton className='h-10 w-72 rounded-lg' />
          <Skeleton className='h-80 rounded-xl' />
        </div>
      )}

      {data && (
        <>
          <div className='grid grid-cols-2 gap-3 sm:gap-4 xl:grid-cols-4'>
            <StatCard
              label='正在录制'
              to='/record-tasks'
              className='min-w-0'
              value={data.activeRecordingCount}
              icon={Radio}
              hint={`${data.liveRoomCount} 在线 · ${data.totalRoomCount} 已添加`}
            />
            <StatCard
              label='等待转码'
              to='/transcode-tasks'
              className='min-w-0'
              value={data.pendingTranscodeCount}
              icon={Film}
              hint={formatRelativeHint(data.oldestTranscodeUpdatedAt)}
            />
            <StatCard
              label='等待上传'
              to='/upload-tasks'
              className='min-w-0'
              value={data.pendingUploadCount}
              icon={Upload}
              hint={`${data.stalledUploadCount ?? 0} 个停滞 · ${data.uploadCleanupFailureCount ?? 0} 个待清理`}
            />
            <StatCard
              label='今日录制'
              to='/daily-reviews'
              className='min-w-0'
              value={formatDuration(data.todayRecordingSeconds)}
              icon={Clock}
              hint={`${formatDataSize(data.todayDataBytes)} · ${data.todayDanmakuCount.toLocaleString()} 条弹幕`}
            />
          </div>

          <div className='grid gap-4 lg:grid-cols-7'>
            <div className='min-w-0 space-y-4 lg:col-span-4'>
              <Card className='min-w-0 gap-0 overflow-hidden py-0'>
                <CardHead
                  title='正在录制'
                  hint={`${allActiveSessions.length} 个进行中`}
                  extra={
                    <div className='flex items-center gap-2.5'>
                      {allActiveSessions.length > 0 && (
                        <span className='relative flex size-2'>
                          <span className='absolute inline-flex size-full animate-ping rounded-full bg-red-400 opacity-75' />
                          <span className='relative inline-flex size-2 rounded-full bg-red-500' />
                        </span>
                      )}
                      <Button size='sm' variant='ghost' asChild className='h-7 px-2 text-xs text-muted-foreground'>
                        <Link to='/record-tasks'>
                          全部任务 <ArrowRight className='size-3.5' />
                        </Link>
                      </Button>
                    </div>
                  }
                />
                <div className='p-4'>
                  {activeSessions.length > 0 ? (
                    <div className='divide-y rounded-lg border'>
                      {activeSessions.map((session) => (
                        <Link
                          key={session.id}
                          to='/record-sessions/$id'
                          params={{ id: session.id }}
                          className='flex items-center gap-3 px-4 py-3 transition-colors first:rounded-t-lg last:rounded-b-lg hover:bg-muted/50'
                        >
                          <span className='flex size-9 shrink-0 items-center justify-center rounded-full bg-primary/10 text-xs font-semibold text-primary'>
                            {roomInitial(session)}
                          </span>
                          <span className='min-w-0 flex-1'>
                            <span className='block truncate text-sm font-medium'>
                              {session.liveRoomTitle}
                            </span>
                            <span className='mt-0.5 flex items-center gap-1.5 truncate text-xs text-muted-foreground'>
                              <PlatformMark name={session.platformName} showLabel={false} />
                              {session.segmentCount} 个分片 · {formatDuration(session.durationSeconds)}
                            </span>
                          </span>
                          <span className='shrink-0 rounded-md bg-red-500/10 px-2 py-1 font-mono text-xs font-medium text-red-600 tabular-nums dark:text-red-400'>
                            {formatTimer(session.durationSeconds)}
                          </span>
                        </Link>
                      ))}
                    </div>
                  ) : (
                    <EmptyState title='当前没有正在录制的直播间' />
                  )}
                </div>
              </Card>

              <Card className='min-w-0 gap-0 overflow-hidden py-0'>
                <CardHead
                  title='最近会话'
                  hint={`最近 ${Math.min(5, otherSessions.length)} 条`}
                  extra={
                    <Button size='sm' variant='ghost' asChild className='h-7 px-2 text-xs text-muted-foreground'>
                      <Link to='/record-tasks'>
                        全部任务 <ArrowRight className='size-3.5' />
                      </Link>
                    </Button>
                  }
                />
                {data.recentSessions.length === 0 ? (
                  <div className='p-4'>
                    <EmptyState title='暂无其他录制会话' />
                  </div>
                ) : (
                  <div className='divide-y'>
                    {otherSessions.slice(0, 5).map((session) => (
                      <Link
                        key={session.id}
                        to='/record-sessions/$id'
                        params={{ id: session.id }}
                        className='flex items-center gap-3 px-5 py-3 transition-colors hover:bg-muted/40'
                      >
                        <span className='flex size-8 shrink-0 items-center justify-center rounded-md bg-muted text-xs font-semibold'>
                          {roomInitial(session)}
                        </span>
                        <div className='min-w-0 flex-1'>
                          <div className='truncate text-sm font-medium'>{session.liveRoomTitle}</div>
                          <div className='mt-0.5 flex flex-wrap items-center gap-x-2 text-xs text-muted-foreground'>
                            <span>{session.platformName}</span>
                            <span>·</span>
                            <span className='tabular-nums'>{session.segmentCount} 个分片</span>
                            <span>·</span>
                            <span className='tabular-nums'>{formatDate(session.startedAt)}</span>
                          </div>
                        </div>
                        <StatusBadge
                          size='sm'
                          label={sessionStatus(session)}
                          status={session.status}
                          context='session'
                        />
                      </Link>
                    ))}
                  </div>
                )}
              </Card>
            </div>

            <div className='min-w-0 space-y-4 lg:col-span-3'>
              <Card className='min-w-0 gap-0 overflow-hidden py-0'>
                <CardHead title='存储容量' />
                <div className='p-5'>
                  <StorageCapacity status={data.storageStatus} />
                </div>
              </Card>

              <Card className='min-w-0 gap-0 overflow-hidden py-0'>
                <CardHead
                  title='今日录制排行'
                  hint='按今日录制时长'
                  extra={
                    <Button size='sm' variant='ghost' asChild className='h-7 px-2 text-xs text-muted-foreground'>
                      <Link to='/daily-reviews'>
                        回顾日报 <ArrowRight className='size-3.5' />
                      </Link>
                    </Button>
                  }
                />
                <div className='p-5'>
                  {data.topRooms.length === 0 ? (
                    <EmptyState title='今日暂无录制' />
                  ) : (
                    <ol className='space-y-4'>
                      {data.topRooms.slice(0, 5).map((room, index) => {
                        const percent = Math.max(
                          6,
                          Math.round((room.totalDurationSeconds / topMaxDuration) * 100)
                        )
                        return (
                          <li key={room.liveRoomId}>
                            <Link
                              to='/live-rooms'
                              className='group -m-1 block space-y-1.5 rounded-lg p-1 transition-colors hover:bg-muted/40'
                            >
                              <div className='flex items-center gap-2.5'>
                                <span
                                  className={cn(
                                    'flex size-5 shrink-0 items-center justify-center rounded-md text-xs font-semibold',
                                    index === 0
                                      ? 'bg-primary text-primary-foreground'
                                      : 'bg-muted text-muted-foreground'
                                  )}
                                >
                                  {index + 1}
                                </span>
                                <span className='min-w-0 flex-1'>
                                  <span className='block truncate text-[13px] font-medium'>
                                    {room.title || room.anchorName || room.roomId}
                                  </span>
                                  <span className='flex items-center gap-1 text-xs text-muted-foreground'>
                                    <PlatformMark name={room.platformName} showLabel={false} />·{' '}
                                    {room.sessionCount} 个会话
                                  </span>
                                </span>
                                <span className='shrink-0 text-xs font-medium text-muted-foreground tabular-nums'>
                                  {formatDuration(room.totalDurationSeconds)}
                                </span>
                              </div>
                              <div className='ms-7 h-1.5 overflow-hidden rounded-full bg-muted'>
                                <div
                                  className='h-full rounded-full bg-primary/80 transition-all'
                                  style={{ width: `${percent}%` }}
                                />
                              </div>
                            </Link>
                          </li>
                        )
                      })}
                    </ol>
                  )}
                </div>
              </Card>
            </div>
          </div>
        </>
      )}
    </Main>
  )
}
