import { useCallback, useState } from 'react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import type { DanmakuEvent, DanmakuResponse, SessionDanmakuResponse } from '@/types'

export function useDanmakuPlayer() {
  const [danmakuEvents, setDanmakuEvents] = useState<DanmakuEvent[]>([])
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')

  const loadTaskDanmaku = useCallback(async (taskId: string): Promise<boolean> => {
    setLoading(true)
    setError('')

    try {
      const { data } = await apiClient.get<DanmakuResponse>(`/record-tasks/${taskId}/danmaku`)
      setDanmakuEvents(data.events)
      return data.events.length > 0
    } catch (err) {
      if ((err as { response?: { status?: number } })?.response?.status === 404) {
        setError('该分片没有弹幕数据。')
      } else {
        setError(getApiErrorMessage(err, '弹幕数据加载失败。'))
      }
      setDanmakuEvents([])
      return false
    } finally {
      setLoading(false)
    }
  }, [])

  const loadSessionDanmaku = useCallback(async (sessionId: string): Promise<boolean> => {
    setLoading(true)
    setError('')

    try {
      const { data } = await apiClient.get<SessionDanmakuResponse>(`/record-sessions/${sessionId}/danmaku`)
      // Flatten all task events into a single list with session-level offsets
      const allEvents: DanmakuEvent[] = []
      for (const task of data.tasks) {
        allEvents.push(...task.events)
      }
      // Sort by offset for proper playback order
      allEvents.sort((a, b) => a.offsetSeconds - b.offsetSeconds)
      setDanmakuEvents(allEvents)
      return allEvents.length > 0
    } catch (err) {
      if ((err as { response?: { status?: number } })?.response?.status === 404) {
        setError('该场次没有弹幕数据。')
      } else {
        setError(getApiErrorMessage(err, '弹幕数据加载失败。'))
      }
      setDanmakuEvents([])
      return false
    } finally {
      setLoading(false)
    }
  }, [])

  const clear = useCallback(() => {
    setDanmakuEvents([])
    setError('')
    setLoading(false)
  }, [])

  return { danmakuEvents, loading, error, loadTaskDanmaku, loadSessionDanmaku, clear }
}
