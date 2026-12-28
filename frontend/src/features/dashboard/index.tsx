import { useCallback, useEffect, useState } from 'react'
import { Link } from '@tanstack/react-router'
import {
  ArrowRight,
  ArrowUpRight,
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
import { Alert, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { EmptyState } from '@/components/empty-state'
import { PlatformMark } from '@/components/platform-mark'
import { StatusBadge } from '@/components/status-badge'
import { StorageCapacity } from '@/components/storage-capacity'
import { cn } from '@/lib/utils'

function formatDuration(seconds?: number) {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds <= 0) return '--'
  const hours = Math.floor(seconds / 3600)
  const minutes = Math.floor((seconds % 3600) / 60)
  if (hours > 0) return `${hours} 小时 ${minutes} 分`
  return `${Math.max(1, minutes)} 分钟`
}

function formatTimer(seconds?: number) {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds < 0) return '--:--:--'
  const hours = Math.floor(seconds / 3600).toString().padStart(2, '0')
  const minutes = Math.floor((seconds % 3600) / 60).toString().padStart(2, '0')
  const remainder = Math.floor(seconds % 60).toString().padStart(2, '0')
  return `${hours}:${minutes}:${remainder}`
}

function formatDataSize(bytes?: number) {
  if (typeof bytes !== 'number' || bytes < 0) return '--'
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 ** 2) return `${(bytes / 1024).toFixed(1)} KB`
  if (bytes < 1024 ** 3) return `${(bytes / 1024 ** 2).toFixed(1)} MB`
  return `${(bytes / 1024 ** 3).toFixed(1)} GB`
}

function formatDate(value?: string) {
  if (!value) return '--'
  return new Date(value).toLocaleString([], {
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit'
  })
}

function formatRelativeHint(value?: string | null) {
  if (!value) return '队列空闲'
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

  const activeSessions =
    data?.recentSessions.filter((item) => [1, 2, 3, 7].includes(item.status)).slice(0, 3) ?? []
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
        <Alert variant='destructive'>
          <AlertTitle>{loadError}</AlertTitle>
        </Alert>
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
              className='min-w-0'
              value={String(data.activeRecordingCount).padStart(2, '0')}
              icon={Radio}
              hint={`${data.liveRoomCount} 在线 · ${data.totalRoomCount} 已添加`}
            />
            <StatCard
              label='等待转码'
              className='min-w-0'
              value={data.pendingTranscodeCount}
              icon={Film}
              hint={formatRelativeHint(data.oldestTranscodeUpdatedAt)}
            />
            <StatCard
              label='等待上传'
              className='min-w-0'
              value={data.pendingUploadCount}
              icon={Upload}
              hint={`${data.stalledUploadCount ?? 0} 个停滞 · ${data.uploadCleanupFailureCount ?? 0} 个待清理`}
            />
            <StatCard
              label='今日录制'
              className='min-w-0'
              value={formatDuration(data.todayRecordingSeconds)}
              icon={Clock}
              hint={`${formatDataSize(data.todayDataBytes)} · ${data.todayDanmakuCount.toLocaleString()} 条弹幕`}
            />
          </div>

          <Tabs defaultValue='overview' className='space-y-4'>
            <TabsList className='h-auto w-full flex-wrap justify-start gap-1 p-1 sm:w-fit'>
              <TabsTrigger value='overview'>实时概览</TabsTrigger>
              <TabsTrigger value='sessions' className='gap-2'>
                最近会话
                <Badge variant='secondary' className='px-1.5'>
                  {data.recentSessions.length}
                </Badge>
              </TabsTrigger>
              <TabsTrigger value='ranking' className='gap-2'>
                今日排行
                <Badge variant='secondary' className='px-1.5'>
                  {data.topRooms.length}
                </Badge>
              </TabsTrigger>
            </TabsList>

            <TabsContent value='overview'>
              <div className='grid gap-4 xl:grid-cols-3'>
                <Card className='min-w-0 gap-0 self-start overflow-hidden py-0 xl:col-span-2'>
                  <CardHead
                    title='正在录制'
                    hint={`${activeSessions.length} 个进行中`}
                    extra={
                      <span className='relative flex size-2'>
                        <span className='absolute inline-flex size-full animate-ping rounded-full bg-red-400 opacity-75' />
                        <span className='relative inline-flex size-2 rounded-full bg-red-500' />
                      </span>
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
                  <CardHead title='存储容量' />
                  <div className='p-5'>
                    <StorageCapacity status={data.storageStatus} />
                  </div>
                </Card>
              </div>
            </TabsContent>

            <TabsContent value='sessions'>
              <Card className='min-w-0 gap-0 overflow-hidden py-0'>
                <CardHead
                  title='最近会话'
                  hint={`共 ${data.recentSessions.length} 条`}
                  extra={
                    <Button size='sm' variant='ghost' asChild className='text-muted-foreground'>
                      <Link to='/record-tasks'>
                        全部会话 <ArrowRight />
                      </Link>
                    </Button>
                  }
                />
                {data.recentSessions.length === 0 ? (
                  <div className='p-6'>
                    <EmptyState title='暂无录制会话' />
                  </div>
                ) : (
                  <div className='overflow-x-auto'>
                    <table className='w-full text-sm'>
                      <thead>
                        <tr className='border-b bg-muted/30 text-left text-xs text-muted-foreground'>
                          <th className='px-5 py-2.5 font-medium'>直播间</th>
                          <th className='w-24 px-3 py-2.5 font-medium'>分片</th>
                          <th className='w-32 px-3 py-2.5 font-medium'>开始时间</th>
                          <th className='w-24 px-3 py-2.5 font-medium'>状态</th>
                          <th className='w-16 px-5 py-2.5' />
                        </tr>
                      </thead>
                      <tbody className='divide-y'>
                        {data.recentSessions.slice(0, 8).map((session) => (
                          <tr key={session.id} className='group hover:bg-muted/40'>
                            <td className='px-5 py-3'>
                              <div className='flex items-center gap-2.5'>
                                <span className='flex size-7 shrink-0 items-center justify-center rounded-md bg-muted text-xs font-semibold'>
                                  {roomInitial(session)}
                                </span>
                                <span className='min-w-0'>
                                  <span className='block truncate font-medium'>
                                    {session.liveRoomTitle}
                                  </span>
                                  <span className='block truncate text-xs text-muted-foreground'>
                                    {session.platformName}
                                  </span>
                                </span>
                              </div>
                            </td>
                            <td className='px-3 py-3 text-xs text-muted-foreground tabular-nums'>
                              {session.segmentCount} 个
                            </td>
                            <td className='px-3 py-3 text-xs whitespace-nowrap text-muted-foreground'>
                              {formatDate(session.startedAt)}
                            </td>
                            <td className='px-3 py-3'>
                              <StatusBadge
                                size='sm'
                                label={sessionStatus(session)}
                                status={session.status}
                                context='session'
                              />
                            </td>
                            <td className='px-5 py-3 text-right'>
                              <Button
                                size='icon'
                                variant='ghost'
                                className='size-7 text-muted-foreground opacity-0 transition-opacity group-hover:opacity-100'
                                asChild
                              >
                                <Link
                                  to='/record-sessions/$id'
                                  params={{ id: session.id }}
                                  aria-label={`查看 ${session.liveRoomTitle}`}
                                >
                                  <ArrowUpRight className='size-4' />
                                </Link>
                              </Button>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </Card>
            </TabsContent>

            <TabsContent value='ranking'>
              <Card className='min-w-0 gap-0 overflow-hidden py-0'>
                <CardHead title='今日录制排行' hint='按直播间的今日录制时长排序' />
                <div className='p-5'>
                  {data.topRooms.length === 0 ? (
                    <EmptyState title='今日暂无录制' />
                  ) : (
                    <ol className='grid gap-x-8 gap-y-4 md:grid-cols-2'>
                      {data.topRooms.map((room, index) => {
                        const percent = Math.max(
                          6,
                          Math.round((room.totalDurationSeconds / topMaxDuration) * 100)
                        )
                        return (
                          <li key={room.liveRoomId}>
                            <Link
                              to='/live-rooms'
                              className='group block space-y-2 rounded-lg p-1 -m-1 transition-colors hover:bg-muted/40'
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
            </TabsContent>
          </Tabs>
        </>
      )}
    </Main>
  )
}
