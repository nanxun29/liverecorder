import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { Loader2 } from 'lucide-react'
import apiClient from '@/api/client'
import { useOperationsStore } from '@/stores/operations-store'
import type { ImportLiveRoomsRequest, ImportLiveRoomsResult, LiveRoom } from '@/types'
import type { OperationJob } from '@/api/operations'
import { platformOptionList } from '@/types'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'
import { roomError, roomTitle } from './utils'

function PlatformOverrideSelect({
  value,
  onChange
}: {
  value: string
  onChange: (value: string) => void
}) {
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger className='w-full'>
        <SelectValue placeholder='自动识别' />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value='auto'>自动识别</SelectItem>
        {platformOptionList.map((option) => (
          <SelectItem key={option.value} value={String(option.value)}>
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

export function CreateRoomDialog({
  open,
  onOpenChange,
  onCreated
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onCreated: () => Promise<void> | void
}) {
  const [url, setUrl] = useState('')
  const [platformOverride, setPlatformOverride] = useState('auto')
  const [loading, setLoading] = useState(false)

  const handleOpenChange = (next: boolean) => {
    if (!next && loading) return
    if (!next) {
      setUrl('')
      setPlatformOverride('auto')
    }
    onOpenChange(next)
  }

  const submit = async () => {
    if (!url.trim()) {
      toast.warning('请输入直播间链接或 roomId。')
      return
    }

    setLoading(true)
    try {
      await apiClient.post<LiveRoom>('/live-rooms', {
        url,
        platformOverride: platformOverride === 'auto' ? null : Number(platformOverride)
      })
      toast.success('直播间已创建。')
      setUrl('')
      setPlatformOverride('auto')
      onOpenChange(false)
      await onCreated()
    } catch (error) {
      toast.error(roomError(error, '创建直播间失败，请稍后重试。'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className='sm:max-w-[560px]'>
        <DialogHeader>
          <DialogTitle>新增直播间</DialogTitle>
        </DialogHeader>
        <div className='space-y-4'>
          <div className='space-y-2'>
            <Label htmlFor='create-room-url'>直播间链接 / roomId</Label>
            <Textarea
              id='create-room-url'
              rows={5}
              value={url}
              onChange={(event) => setUrl(event.target.value)}
              placeholder='粘贴直播间链接或输入 roomId'
            />
          </div>
          <div className='space-y-2'>
            <Label>平台覆盖</Label>
            <PlatformOverrideSelect value={platformOverride} onChange={setPlatformOverride} />
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' disabled={loading} onClick={() => handleOpenChange(false)}>
            取消
          </Button>
          <Button disabled={loading} onClick={() => void submit()}>
            {loading && <Loader2 className='animate-spin' />}
            创建直播间
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function ImportRoomsDialog({
  open,
  onOpenChange,
  onTracked
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onTracked: () => Promise<void> | void
}) {
  const [content, setContent] = useState('')
  const [platformOverride, setPlatformOverride] = useState('auto')
  const [detectRoomMetadata, setDetectRoomMetadata] = useState(true)
  const [detectLiveStatus, setDetectLiveStatus] = useState(true)
  const [loading, setLoading] = useState(false)
  const [result, setResult] = useState<ImportLiveRoomsResult | null>(null)

  const handleOpenChange = (next: boolean) => {
    if (!next && loading) return
    if (!next) {
      setContent('')
      setPlatformOverride('auto')
      setDetectRoomMetadata(true)
      setDetectLiveStatus(true)
      setResult(null)
    }
    onOpenChange(next)
  }

  const submit = async () => {
    if (!content.trim()) {
      toast.warning('请输入要导入的直播间列表。')
      return
    }

    setLoading(true)
    setResult(null)
    try {
      const payload: ImportLiveRoomsRequest = {
        content,
        platformOverride: platformOverride === 'auto' ? null : Number(platformOverride),
        detectRoomMetadata,
        detectLiveStatus
      }
      const { data } = await apiClient.post<OperationJob>('/live-rooms/import', payload)
      useOperationsStore.getState().track(data, (job) => {
        const jobResult = job.result as
          | {
              successCount?: number
              failedCount?: number
              createdCount?: number
              updatedCount?: number
            }
          | undefined
        if (job.status === 'succeeded') {
          setResult({
            totalCount: (jobResult?.successCount ?? 0) + (jobResult?.failedCount ?? 0),
            successCount: jobResult?.successCount ?? 0,
            failedCount: jobResult?.failedCount ?? 0,
            createdCount: jobResult?.createdCount ?? 0,
            updatedCount: jobResult?.updatedCount ?? 0,
            items: []
          })
          toast.success(
            `导入完成：成功 ${jobResult?.successCount ?? 0} 条，失败 ${jobResult?.failedCount ?? 0} 条。`
          )
        }
        void onTracked()
      })
      toast.success('导入已提交到后台，可在任务进度卡片中查看或取消。')
    } catch (error) {
      toast.error(roomError(error, '提交导入任务失败，请稍后重试。'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className='max-h-[90svh] overflow-y-auto sm:max-w-[720px]'>
        <DialogHeader>
          <DialogTitle>批量导入直播间</DialogTitle>
        </DialogHeader>

        <div className='space-y-4'>
          <div className='space-y-2'>
            <Label htmlFor='import-room-content'>直播间列表</Label>
            <Textarea
              id='import-room-content'
              rows={10}
              value={content}
              onChange={(event) => setContent(event.target.value)}
              placeholder={
                'https://live.douyin.com/845878323112,主播: 熊宇一\nhttps://www.twitch.tv/example_channel\nhttps://www.youtube.com/watch?v=example12345'
              }
            />
          </div>

          <div className='space-y-2'>
            <Label>平台覆盖</Label>
            <PlatformOverrideSelect value={platformOverride} onChange={setPlatformOverride} />
          </div>

          <div className='grid gap-3 sm:grid-cols-2'>
            <div className='flex items-start justify-between gap-3 rounded-lg border p-3'>
              <div>
                <div className='text-sm font-medium'>检测直播间信息</div>
                <div className='mt-1 text-xs text-muted-foreground'>
                  导入时拉取标题、头像等信息
                </div>
              </div>
              <Switch checked={detectRoomMetadata} onCheckedChange={setDetectRoomMetadata} />
            </div>
            <div className='flex items-start justify-between gap-3 rounded-lg border p-3'>
              <div>
                <div className='text-sm font-medium'>检测开播状态</div>
                <div className='mt-1 text-xs text-muted-foreground'>
                  导入时立即检查是否开播并触发自动录制
                </div>
              </div>
              <Switch checked={detectLiveStatus} onCheckedChange={setDetectLiveStatus} />
            </div>
          </div>

          {result && (
            <Alert>
              <AlertTitle>导入结果</AlertTitle>
              <AlertDescription>
                共 {result.totalCount} 条，成功 {result.successCount} 条，新增 {result.createdCount}{' '}
                条，更新 {result.updatedCount} 条，失败 {result.failedCount} 条
              </AlertDescription>
            </Alert>
          )}
        </div>

        <DialogFooter>
          <Button variant='outline' disabled={loading} onClick={() => handleOpenChange(false)}>
            关闭
          </Button>
          <Button disabled={loading || !content.trim()} onClick={() => void submit()}>
            {loading && <Loader2 className='animate-spin' />}
            开始导入
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function StartRecordingDialog({
  open,
  onOpenChange,
  room
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  room: LiveRoom | null
}) {
  const [preferredQuality, setPreferredQuality] = useState('origin')
  const [outputFormat, setOutputFormat] = useState('0')
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (room) {
      setPreferredQuality(room.effectiveSettings.preferredQuality)
      setOutputFormat(String(room.effectiveSettings.outputFormat))
    }
  }, [room])

  const submit = async () => {
    if (!room) return
    setLoading(true)
    try {
      await apiClient.post('/record-tasks/start', {
        liveRoomId: room.id,
        preferredQuality,
        outputFormat: Number(outputFormat)
      })
      toast.success('录制任务已启动。')
      onOpenChange(false)
    } catch (error) {
      toast.error(roomError(error, '启动录制失败，请稍后重试。'))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className='sm:max-w-[460px]'>
        <DialogHeader>
          <DialogTitle>启动录制任务</DialogTitle>
          <DialogDescription>{room ? roomTitle(room) : ''}</DialogDescription>
        </DialogHeader>
        <div className='space-y-4'>
          <div className='space-y-2'>
            <Label>清晰度</Label>
            <Select value={preferredQuality} onValueChange={setPreferredQuality}>
              <SelectTrigger className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {['原画', '超清', '高清', '标清'].map((label, index) => (
                  <SelectItem key={label} value={['origin', 'FULL_HD', 'HD', 'SD'][index]}>
                    {label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <div className='space-y-2'>
            <Label>输出格式</Label>
            <Select value={outputFormat} onValueChange={setOutputFormat}>
              <SelectTrigger className='w-full'>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value='0'>MP4</SelectItem>
                <SelectItem value='1'>TS</SelectItem>
              </SelectContent>
            </Select>
          </div>
        </div>
        <DialogFooter>
          <Button variant='outline' disabled={loading} onClick={() => onOpenChange(false)}>
            取消
          </Button>
          <Button disabled={loading} onClick={() => void submit()}>
            {loading && <Loader2 className='animate-spin' />}
            启动
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
