import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import {
  AlertCircle,
  ChevronRight,
  FileText,
  FolderOpen,
  MoreHorizontal,
  RefreshCw,
  Search,
  Video
} from 'lucide-react'
import apiClient, { buildApiUrl, getApiErrorMessage } from '@/api/client'
import { useJobSubmission } from '@/hooks/use-job-submission'
import { Main } from '@/components/layout/main'
import { MetricChips, PageHeader } from '@/components/page-header'
import { EmptyState } from '@/components/empty-state'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import {
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger
} from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow
} from '@/components/ui/table'
import type { MediaBrowserItem, MediaBrowserResponse } from '@/types'
import { formatDate, formatFileSize } from '@/lib/format'

function typeLabel(type: string) {
  switch (type) {
    case 'directory':
      return '目录'
    case 'mp4':
      return 'MP4'
    case 'ts':
      return 'TS'
    case 'xml':
      return 'XML'
    default:
      return '其他'
  }
}

function iconForItem(item: MediaBrowserItem) {
  if (item.type === 'directory') return FolderOpen
  if (item.type === 'mp4') return Video
  return FileText
}

export function MediaBrowserPage() {
  const { submitJob } = useJobSubmission()
  const directoryRequest = useRef<AbortController | null>(null)

  const [loading, setLoading] = useState(false)
  const [transcodePath, setTranscodePath] = useState<string | null>(null)
  const [loadError, setLoadError] = useState('')
  const [browser, setBrowser] = useState<MediaBrowserResponse | null>(null)
  const [previewVisible, setPreviewVisible] = useState(false)
  const [previewTitle, setPreviewTitle] = useState('')
  const [previewUrl, setPreviewUrl] = useState('')
  const [mediaSearch, setMediaSearch] = useState('')
  const [mediaType, setMediaType] = useState('all')

  const directoryCount = browser?.items.filter((item) => item.type === 'directory').length ?? 0
  const mediaFileCount = browser?.items.filter((item) => item.type !== 'directory').length ?? 0
  const transcodeReadyCount = browser?.items.filter((item) => item.canTranscode).length ?? 0

  const filteredItems = useMemo(() => {
    const keyword = mediaSearch.trim().toLowerCase()
    return (browser?.items ?? []).filter((item) => {
      const matchesKeyword =
        !keyword ||
        [item.name, item.relativePath].some((value) => value.toLowerCase().includes(keyword))
      const matchesType =
        mediaType === 'all' ||
        (mediaType === 'directory' && item.type === 'directory') ||
        (mediaType === 'video' && (item.type === 'mp4' || item.type === 'ts')) ||
        (mediaType === 'xml' && item.type === 'xml') ||
        (mediaType === 'other' && !['directory', 'mp4', 'ts', 'xml'].includes(item.type))
      return matchesKeyword && matchesType
    })
  }, [browser, mediaSearch, mediaType])

  const loadDirectory = useCallback(async (path = '') => {
    setLoading(true)
    setLoadError('')
    setMediaSearch('')
    setMediaType('all')
    directoryRequest.current?.abort()
    const controller = new AbortController()
    directoryRequest.current = controller

    try {
      const { data } = await apiClient.get<MediaBrowserResponse>('/media/browser', {
        params: { path },
        signal: controller.signal
      })
      setBrowser(data)
    } catch (error) {
      if (controller.signal.aborted) {
        return
      }
      setLoadError(getApiErrorMessage(error, '录制目录加载失败，请稍后重试。'))
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void loadDirectory()
    return () => {
      directoryRequest.current?.abort()
    }
  }, [loadDirectory])

  function clearFilters() {
    setMediaSearch('')
    setMediaType('all')
  }

  function openDirectory(path: string) {
    void loadDirectory(path)
  }

  function refreshCurrentDirectory() {
    void loadDirectory(browser?.currentPath ?? '')
  }

  async function transcodeFile(item: MediaBrowserItem) {
    setTranscodePath(item.relativePath)
    try {
      // ffmpeg runs in the background: the page stays responsive and the job can be cancelled.
      await submitJob(
        '/media/transcode-file',
        { relativePath: item.relativePath },
        {
          successMessage: '转码已提交到后台，可在进度卡片中查看进度或取消。',
          onSettled: (job) => {
            if (job.status === 'succeeded') {
              void loadDirectory(browser?.currentPath ?? '')
            }
          }
        }
      )
    } finally {
      setTranscodePath(null)
    }
  }

  function previewVideo(item: MediaBrowserItem) {
    setPreviewTitle(item.name)
    setPreviewUrl(buildApiUrl('/media/file', { path: item.relativePath }))
    setPreviewVisible(true)
  }

  function openFile(item: MediaBrowserItem, download = false) {
    const url = buildApiUrl('/media/file', {
      path: item.relativePath,
      download: download ? 'true' : undefined
    })
    window.open(url, '_blank', 'noopener,noreferrer')
  }

  const breadcrumbs = browser?.breadcrumbs ?? []

  return (
    <Main className='space-y-6'>
      <PageHeader
        title='录制目录'
        actions={
          <Button variant='outline' onClick={refreshCurrentDirectory}>
            <RefreshCw className='size-4' />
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
        <div className='flex flex-col gap-3 border-b px-5 py-4 lg:flex-row lg:items-center lg:justify-between'>
          <nav className='flex min-w-0 flex-wrap items-center gap-1 text-sm' aria-label='目录路径'>
            <FolderOpen className='me-1 size-4 shrink-0 text-muted-foreground' />
            {breadcrumbs.length === 0 && (
              <span className='font-medium text-foreground'>根目录</span>
            )}
            {breadcrumbs.map((breadcrumb, index) => (
              <span key={breadcrumb.relativePath || 'root'} className='flex min-w-0 items-center gap-1'>
                {index > 0 && <ChevronRight className='size-3.5 shrink-0 text-muted-foreground/60' />}
                <button
                  type='button'
                  className={
                    index === breadcrumbs.length - 1
                      ? 'max-w-[220px] truncate font-medium text-foreground'
                      : 'max-w-[180px] truncate text-muted-foreground transition-colors hover:text-foreground'
                  }
                  onClick={() => openDirectory(breadcrumb.relativePath)}
                >
                  {breadcrumb.label}
                </button>
              </span>
            ))}
          </nav>

          <div className='flex flex-wrap items-center gap-2'>
            <MetricChips
              items={[
                { label: '子目录', value: directoryCount },
                { label: '媒体文件', value: mediaFileCount },
                { label: '待转码', value: transcodeReadyCount, tone: 'amber' }
              ]}
            />
            {browser?.parentPath !== undefined && browser?.parentPath !== null && (
              <Button
                size='sm'
                variant='outline'
                onClick={() => openDirectory(browser.parentPath || '')}
              >
                返回上级
              </Button>
            )}
          </div>
        </div>

        <div className='flex flex-col gap-2 border-b px-4 py-3 sm:flex-row sm:items-center'>
          <div className='relative w-full sm:w-80'>
            <Search className='pointer-events-none absolute top-1/2 inset-s-2.5 size-4 -translate-y-1/2 text-muted-foreground' />
            <Input
              value={mediaSearch}
              onChange={(event) => setMediaSearch(event.target.value)}
              placeholder='搜索文件名或相对路径'
              className='ps-8'
            />
          </div>
          <Select value={mediaType} onValueChange={setMediaType}>
            <SelectTrigger className='w-[132px]' aria-label='文件类型筛选'>
              <SelectValue placeholder='全部类型' />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value='all'>全部类型</SelectItem>
              <SelectItem value='directory'>目录</SelectItem>
              <SelectItem value='video'>视频</SelectItem>
              <SelectItem value='xml'>XML</SelectItem>
              <SelectItem value='other'>其他</SelectItem>
            </SelectContent>
          </Select>
          <span className='text-xs text-muted-foreground tabular-nums sm:ml-auto'>
            {filteredItems.length} / {browser?.items.length ?? 0}
          </span>
        </div>

        {loading && !browser ? (
          <div className='space-y-2 p-4'>
            {Array.from({ length: 8 }).map((_, index) => (
              <Skeleton key={index} className='h-12 w-full rounded-lg' />
            ))}
          </div>
        ) : browser && filteredItems.length === 0 ? (
          <div className='p-4'>
            <EmptyState
              title={browser.items.length === 0 ? '目录为空' : '没有匹配的文件'}
              actionText={browser.items.length === 0 ? undefined : '清除筛选'}
              onAction={browser.items.length === 0 ? undefined : clearFilters}
            />
          </div>
        ) : browser ? (
          <div className='overflow-x-auto' data-testid='media-table-scroll'>
            <Table>
              <TableHeader>
                <TableRow className='bg-muted/30 hover:bg-muted/30'>
                  <TableHead className='min-w-[280px] ps-4'>名称</TableHead>
                  <TableHead className='w-[90px]'>类型</TableHead>
                  <TableHead className='w-[110px]'>大小</TableHead>
                  <TableHead className='w-[170px]'>修改时间</TableHead>
                  <TableHead className='w-[130px] pe-4 text-right'>操作</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {filteredItems.map((row) => {
                  const Icon = iconForItem(row)
                  return (
                    <TableRow key={row.relativePath} className='group'>
                      <TableCell className='ps-4'>
                        <div className='flex items-center gap-3'>
                          <span
                            className={
                              row.type === 'directory'
                                ? 'flex size-9 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary'
                                : row.type === 'mp4'
                                  ? 'flex size-9 shrink-0 items-center justify-center rounded-lg bg-sky-500/10 text-sky-600 dark:text-sky-400'
                                  : 'flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted text-muted-foreground'
                            }
                          >
                            <Icon className='size-4' />
                          </span>
                          <div className='min-w-0'>
                            <div className='truncate text-sm font-medium'>{row.name}</div>
                            {row.relativePath !== row.name && (
                              <div className='mt-0.5 truncate font-mono text-xs text-muted-foreground'>
                                {row.relativePath}
                              </div>
                            )}
                          </div>
                        </div>
                      </TableCell>
                      <TableCell>
                        <span className='rounded-md border bg-background px-1.5 py-0.5 text-xs font-medium text-muted-foreground'>
                          {typeLabel(row.type)}
                        </span>
                      </TableCell>
                      <TableCell className='text-xs text-muted-foreground tabular-nums'>
                        {formatFileSize(row.sizeBytes)}
                      </TableCell>
                      <TableCell className='text-xs whitespace-nowrap text-muted-foreground'>
                        {formatDate(row.modifiedAt)}
                      </TableCell>
                      <TableCell className='pe-4'>
                        <div className='flex items-center justify-end gap-1'>
                          {row.type === 'directory' ? (
                            <Button size='sm' variant='outline' onClick={() => openDirectory(row.relativePath)}>
                              打开
                              <ChevronRight />
                            </Button>
                          ) : row.type === 'mp4' ? (
                            <Button size='sm' onClick={() => previewVideo(row)}>
                              预览
                            </Button>
                          ) : row.type === 'xml' ? (
                            <Button size='sm' onClick={() => openFile(row)}>
                              查看
                            </Button>
                          ) : (
                            <Button size='sm' onClick={() => openFile(row, true)}>
                              下载
                            </Button>
                          )}

                          {row.type !== 'directory' &&
                            (row.canTranscode || row.type === 'mp4' || row.type === 'xml') && (
                              <DropdownMenu>
                                <DropdownMenuTrigger asChild>
                                  <Button
                                    size='sm'
                                    variant='ghost'
                                    className='size-7 px-0'
                                    aria-label='文件操作'
                                  >
                                    <MoreHorizontal />
                                  </Button>
                                </DropdownMenuTrigger>
                                <DropdownMenuContent align='end'>
                                  {row.type === 'xml' && (
                                    <DropdownMenuItem onClick={() => openFile(row, true)}>
                                      下载文件
                                    </DropdownMenuItem>
                                  )}
                                  {row.canTranscode && (
                                    <DropdownMenuItem
                                      disabled={transcodePath === row.relativePath}
                                      onClick={() => void transcodeFile(row)}
                                    >
                                      转码为 MP4
                                    </DropdownMenuItem>
                                  )}
                                </DropdownMenuContent>
                              </DropdownMenu>
                            )}
                        </div>
                      </TableCell>
                    </TableRow>
                  )
                })}
              </TableBody>
            </Table>
          </div>
        ) : null}
      </Card>

      <Dialog open={previewVisible} onOpenChange={setPreviewVisible}>
        <DialogContent className='w-[min(980px,92vw)] sm:max-w-[980px]'>
          <DialogHeader>
            <DialogTitle className='break-all'>{previewTitle}</DialogTitle>
          </DialogHeader>
          {previewUrl && (
            <video
              className='max-h-[72vh] w-full rounded-lg bg-black'
              src={previewUrl}
              controls
              preload='metadata'
            />
          )}
        </DialogContent>
      </Dialog>
    </Main>
  )
}
