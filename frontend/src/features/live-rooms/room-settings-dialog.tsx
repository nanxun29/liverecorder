import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { Loader2 } from 'lucide-react'
import apiClient from '@/api/client'
import type { LiveRoom } from '@/types'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import {
  booleanOverrideOptions,
  inheritValue,
  nullableBooleanToInput,
  nullableNumberFromSelect,
  nullableNumberToInput,
  nullableString,
  nullableStringFromSelect,
  outputFormatOptions,
  parseNullableBoolean,
  qualityOptions,
  recordingTemplateOptions,
  roomError,
  roomTitle,
  saveModeOptions,
  validateNullableInt
} from './utils'

interface SettingsFormState {
  remark: string
  alias: string
  pollingIntervalSecondsOverride: string
  isPinned: boolean
  isPriority: boolean
  preferredQualityOverride: string
  outputFormatOverride: string
  saveModeOverride: string
  recordingTemplateOverride: string
  segmentDurationMinutesOverride: string
  enableAutoReconnectOverride: string
  reconnectDelayMaxSecondsOverride: string
  readWriteTimeoutMillisecondsOverride: string
  enableDanmakuRecordingOverride: string
  danmakuIncludeNonChatEventsOverride: string
  danmakuMinPollIntervalMillisecondsOverride: string
  danmakuRetryDelayMaxSecondsOverride: string
}

function buildFormState(room: LiveRoom): SettingsFormState {
  return {
    remark: room.remark ?? '',
    alias: room.alias ?? '',
    pollingIntervalSecondsOverride: nullableNumberToInput(room.pollingIntervalSecondsOverride),
    isPinned: room.isPinned,
    isPriority: room.isPriority,
    preferredQualityOverride: room.overrides.preferredQuality ?? inheritValue,
    outputFormatOverride: room.overrides.outputFormat != null ? String(room.overrides.outputFormat) : inheritValue,
    saveModeOverride: room.overrides.saveMode != null ? String(room.overrides.saveMode) : inheritValue,
    recordingTemplateOverride:
      room.overrides.recordingTemplate != null ? String(room.overrides.recordingTemplate) : inheritValue,
    segmentDurationMinutesOverride: nullableNumberToInput(room.overrides.segmentDurationMinutes),
    enableAutoReconnectOverride: nullableBooleanToInput(room.overrides.enableAutoReconnect),
    reconnectDelayMaxSecondsOverride: nullableNumberToInput(room.overrides.reconnectDelayMaxSeconds),
    readWriteTimeoutMillisecondsOverride:
      room.overrides.readWriteTimeoutMilliseconds != null
        ? String(Number((room.overrides.readWriteTimeoutMilliseconds / 1_000_000).toFixed(2)))
        : '',
    enableDanmakuRecordingOverride: nullableBooleanToInput(room.overrides.enableDanmakuRecording),
    danmakuIncludeNonChatEventsOverride: nullableBooleanToInput(room.overrides.danmakuIncludeNonChatEvents),
    danmakuMinPollIntervalMillisecondsOverride: nullableNumberToInput(
      room.overrides.danmakuMinPollIntervalMilliseconds
    ),
    danmakuRetryDelayMaxSecondsOverride: nullableNumberToInput(room.overrides.danmakuRetryDelayMaxSeconds)
  }
}

function OverrideSelect({
  value,
  onChange,
  options,
  disabled = false
}: {
  value: string
  onChange: (value: string) => void
  options: readonly { value: string; label: string }[]
  disabled?: boolean
}) {
  const deduped = options.filter((option) => option.value !== inheritValue)
  return (
    <Select value={value} onValueChange={onChange} disabled={disabled}>
      <SelectTrigger className='w-full'>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value={inheritValue}>跟随全局</SelectItem>
        {deduped.map((option) => (
          <SelectItem key={option.value} value={option.value}>
            {option.label}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

export function RoomSettingsDialog({
  open,
  onOpenChange,
  room,
  onSaved
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  room: LiveRoom | null
  onSaved: (room: LiveRoom) => void
}) {
  const [form, setForm] = useState<SettingsFormState | null>(null)
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (open && room) {
      setForm(buildFormState(room))
    }
  }, [open, room])

  const update = <K extends keyof SettingsFormState>(key: K, value: SettingsFormState[K]) => {
    setForm((prev) => (prev ? { ...prev, [key]: value } : prev))
  }

  const handleOpenChange = (next: boolean) => {
    if (!next && loading) return
    onOpenChange(next)
  }

  const save = async () => {
    if (!room || !form) return

    const polling = validateNullableInt(form.pollingIntervalSecondsOverride, '检测间隔（秒）', 5, 3600)
    const segmentDuration = validateNullableInt(form.segmentDurationMinutesOverride, '分段时长（分钟）', 1, 720)
    const reconnectDelay = validateNullableInt(form.reconnectDelayMaxSecondsOverride, '最大重连延迟（秒）', 1, 600)
    const rwTimeoutRaw = form.readWriteTimeoutMillisecondsOverride.trim()
    let rwTimeoutMicroseconds: number | null = null
    if (rwTimeoutRaw !== '') {
      const parsedSeconds = Number(rwTimeoutRaw)
      if (!Number.isFinite(parsedSeconds) || parsedSeconds < 0.1 || parsedSeconds > 60) {
        toast.warning('读写超时（秒）需在 0.1 到 60 之间')
        return
      }
      rwTimeoutMicroseconds = Math.round(parsedSeconds * 1_000_000)
    }
    const danmakuPoll = validateNullableInt(
      form.danmakuMinPollIntervalMillisecondsOverride,
      '弹幕最小轮询间隔（毫秒）',
      100,
      60000
    )
    const danmakuRetry = validateNullableInt(
      form.danmakuRetryDelayMaxSecondsOverride,
      '弹幕最大重试延迟（秒）',
      1,
      600
    )

    for (const check of [polling, segmentDuration, reconnectDelay, danmakuPoll, danmakuRetry]) {
      if (!check.ok) {
        toast.warning(check.error)
        return
      }
    }

    setLoading(true)
    try {
      const [metaRes, settingsRes] = await Promise.all([
        apiClient.put<LiveRoom>(`/live-rooms/${room.id}/metadata`, {
          remark: nullableString(form.remark),
          isPinned: form.isPinned,
          alias: nullableString(form.alias),
          isPriority: form.isPriority,
          pollingIntervalSecondsOverride: polling.ok ? polling.value : null
        }),
        apiClient.put<LiveRoom>(`/live-rooms/${room.id}/settings`, {
          preferredQualityOverride: nullableStringFromSelect(form.preferredQualityOverride),
          outputFormatOverride: nullableNumberFromSelect(form.outputFormatOverride),
          saveModeOverride: nullableNumberFromSelect(form.saveModeOverride),
          recordingTemplateOverride: nullableNumberFromSelect(form.recordingTemplateOverride),
          segmentDurationMinutesOverride: segmentDuration.ok ? segmentDuration.value : null,
          enableAutoReconnectOverride: parseNullableBoolean(form.enableAutoReconnectOverride),
          reconnectDelayMaxSecondsOverride: reconnectDelay.ok ? reconnectDelay.value : null,
          readWriteTimeoutMillisecondsOverride: rwTimeoutMicroseconds,
          enableDanmakuRecordingOverride: parseNullableBoolean(form.enableDanmakuRecordingOverride),
          danmakuIncludeNonChatEventsOverride: parseNullableBoolean(form.danmakuIncludeNonChatEventsOverride),
          danmakuMinPollIntervalMillisecondsOverride: danmakuPoll.ok ? danmakuPoll.value : null,
          danmakuRetryDelayMaxSecondsOverride: danmakuRetry.ok ? danmakuRetry.value : null
        })
      ])

      const merged: LiveRoom = {
        ...settingsRes.data,
        remark: metaRes.data.remark,
        isPinned: metaRes.data.isPinned,
        alias: metaRes.data.alias,
        isPriority: metaRes.data.isPriority,
        pollingIntervalSecondsOverride: metaRes.data.pollingIntervalSecondsOverride,
        updatedAt:
          metaRes.data.updatedAt > settingsRes.data.updatedAt
            ? metaRes.data.updatedAt
            : settingsRes.data.updatedAt
      }

      onSaved(merged)
      toast.success('直播间配置已保存')
      onOpenChange(false)
    } catch (error) {
      toast.error(roomError(error, '保存直播间配置失败，请稍后重试'))
    } finally {
      setLoading(false)
    }
  }

  const singleFileMode = form?.saveModeOverride === '0'
  const reconnectDisabled = form?.enableAutoReconnectOverride === 'false'
  const danmakuDisabled = form?.enableDanmakuRecordingOverride === 'false'

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className='flex max-h-[90svh] flex-col gap-0 overflow-hidden p-0 sm:max-w-[840px]'>
        <DialogHeader className='shrink-0 border-b px-6 py-4'>
          <DialogTitle>直播间录制配置</DialogTitle>
          <DialogDescription>当前直播间：{room ? roomTitle(room) : '--'}</DialogDescription>
        </DialogHeader>

        {form && room && (
          <div className='flex-1 space-y-5 overflow-y-auto px-6 py-5'>
            <div className='grid gap-4 sm:grid-cols-2'>
              <div className='space-y-2'>
                <Label htmlFor='room-remark'>备注</Label>
                <Input
                  id='room-remark'
                  value={form.remark}
                  onChange={(event) => update('remark', event.target.value)}
                  placeholder='可选备注'
                />
              </div>
              <div className='space-y-2'>
                <Label htmlFor='room-alias'>主播别名</Label>
                <Input
                  id='room-alias'
                  value={form.alias}
                  onChange={(event) => update('alias', event.target.value)}
                  placeholder='用于显示或录制目录命名'
                />
              </div>
              <div className='space-y-2'>
                <Label htmlFor='room-polling'>直播间检测间隔（秒）</Label>
                <Input
                  id='room-polling'
                  type='number'
                  min={5}
                  max={3600}
                  value={form.pollingIntervalSecondsOverride}
                  onChange={(event) => update('pollingIntervalSecondsOverride', event.target.value)}
                  placeholder='留空则跟随全局'
                />
              </div>
              <div className='flex flex-wrap items-end gap-x-6 gap-y-2 pb-2'>
                <label className='flex items-center gap-2 text-sm'>
                  <Switch
                    checked={form.isPinned}
                    onCheckedChange={(checked) => update('isPinned', checked)}
                  />
                  置顶常用直播间
                </label>
                <label className='flex items-center gap-2 text-sm'>
                  <Switch
                    checked={form.isPriority}
                    onCheckedChange={(checked) => update('isPriority', checked)}
                  />
                  重点主播
                </label>
              </div>
            </div>

            <div className='border-t pt-4'>
              <h4 className='mb-1 text-sm font-semibold'>录制覆盖</h4>
              <p className='mb-3 text-xs text-muted-foreground'>
                留空或选择“跟随全局”时使用系统全局配置。
              </p>
              <div className='grid gap-4 sm:grid-cols-2'>
                <div className='space-y-2'>
                  <Label>画质</Label>
                  <OverrideSelect
                    value={form.preferredQualityOverride}
                    onChange={(value) => update('preferredQualityOverride', value)}
                    options={qualityOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>输出格式</Label>
                  <OverrideSelect
                    value={form.outputFormatOverride}
                    onChange={(value) => update('outputFormatOverride', value)}
                    options={outputFormatOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>保存模式</Label>
                  <OverrideSelect
                    value={form.saveModeOverride}
                    onChange={(value) => update('saveModeOverride', value)}
                    options={saveModeOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>录制模板</Label>
                  <OverrideSelect
                    value={form.recordingTemplateOverride}
                    onChange={(value) => update('recordingTemplateOverride', value)}
                    options={recordingTemplateOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-segment-duration'>分段时长（分钟）</Label>
                  <Input
                    id='room-segment-duration'
                    type='number'
                    min={1}
                    max={720}
                    disabled={singleFileMode}
                    value={form.segmentDurationMinutesOverride}
                    onChange={(event) => update('segmentDurationMinutesOverride', event.target.value)}
                    placeholder={`跟随全局（当前 ${room.effectiveSettings.segmentDurationMinutes}）`}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>自动重连</Label>
                  <OverrideSelect
                    value={form.enableAutoReconnectOverride}
                    onChange={(value) => update('enableAutoReconnectOverride', value)}
                    options={booleanOverrideOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-reconnect-delay'>最大重连延迟（秒）</Label>
                  <Input
                    id='room-reconnect-delay'
                    type='number'
                    min={1}
                    max={600}
                    disabled={reconnectDisabled}
                    value={form.reconnectDelayMaxSecondsOverride}
                    onChange={(event) => update('reconnectDelayMaxSecondsOverride', event.target.value)}
                    placeholder={`跟随全局（当前 ${room.effectiveSettings.reconnectDelayMaxSeconds}）`}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-rw-timeout'>读写超时（秒）</Label>
                  <Input
                    id='room-rw-timeout'
                    type='number'
                    min={0.1}
                    max={60}
                    step={1}
                    value={form.readWriteTimeoutMillisecondsOverride}
                    onChange={(event) => update('readWriteTimeoutMillisecondsOverride', event.target.value)}
                    placeholder={`跟随全局（当前 ${Number((room.effectiveSettings.readWriteTimeoutMilliseconds / 1_000_000).toFixed(2))} 秒）`}
                  />
                  <p className='text-[11px] text-muted-foreground'>
                    支持 0.1–60 秒，保存时自动换算为 FFmpeg -rw_timeout 微秒值
                  </p>
                </div>
                <div className='space-y-2'>
                  <Label>启用弹幕录制</Label>
                  <OverrideSelect
                    value={form.enableDanmakuRecordingOverride}
                    onChange={(value) => update('enableDanmakuRecordingOverride', value)}
                    options={booleanOverrideOptions}
                  />
                </div>
                <div className='space-y-2'>
                  <Label>记录非聊天事件</Label>
                  <OverrideSelect
                    value={form.danmakuIncludeNonChatEventsOverride}
                    onChange={(value) => update('danmakuIncludeNonChatEventsOverride', value)}
                    options={booleanOverrideOptions}
                    disabled={danmakuDisabled}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-danmaku-poll'>弹幕最小轮询间隔（毫秒）</Label>
                  <Input
                    id='room-danmaku-poll'
                    type='number'
                    min={100}
                    max={60000}
                    disabled={danmakuDisabled}
                    value={form.danmakuMinPollIntervalMillisecondsOverride}
                    onChange={(event) =>
                      update('danmakuMinPollIntervalMillisecondsOverride', event.target.value)
                    }
                    placeholder={`跟随全局（当前 ${room.effectiveSettings.danmakuMinPollIntervalMilliseconds}）`}
                  />
                </div>
                <div className='space-y-2'>
                  <Label htmlFor='room-danmaku-retry'>弹幕最大重试延迟（秒）</Label>
                  <Input
                    id='room-danmaku-retry'
                    type='number'
                    min={1}
                    max={600}
                    disabled={danmakuDisabled}
                    value={form.danmakuRetryDelayMaxSecondsOverride}
                    onChange={(event) => update('danmakuRetryDelayMaxSecondsOverride', event.target.value)}
                    placeholder={`跟随全局（当前 ${room.effectiveSettings.danmakuRetryDelayMaxSeconds}）`}
                  />
                </div>
              </div>
            </div>
          </div>
        )}

        <DialogFooter className='shrink-0 border-t px-6 py-3.5'>
          <Button variant='outline' disabled={loading} onClick={() => handleOpenChange(false)}>
            取消
          </Button>
          <Button disabled={loading || !form} onClick={() => void save()}>
            {loading && <Loader2 className='animate-spin' />}
            保存配置
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
