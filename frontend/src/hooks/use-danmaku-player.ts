import { useCallback, useEffect, useRef, useState } from 'react'
import apiClient, { getApiErrorMessage } from '@/api/client'
import type { DanmakuEvent, DanmakuResponse } from '@/types'

export interface LoadDanmakuResult {
  ok: boolean
  events: DanmakuEvent[]
  error: string
}

export function useDanmakuPlayer() {
  const [danmakuEvents, setDanmakuEvents] = useState<DanmakuEvent[]>([])
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')
  const controllerRef = useRef<AbortController | null>(null)

  const clear = useCallback(() => {
    controllerRef.current?.abort()
    controllerRef.current = null
    setDanmakuEvents([])
    setError('')
    setLoading(false)
  }, [])

  useEffect(() => clear, [clear])

  const loadTaskDanmaku = useCallback(async (taskId: string): Promise<LoadDanmakuResult> => {
    controllerRef.current?.abort()
    const controller = new AbortController()
    controllerRef.current = controller

    setLoading(true)
    setError('')

    try {
      const { data } = await apiClient.get<DanmakuResponse>(`/record-tasks/${taskId}/danmaku`, {
        signal: controller.signal
      })
      const events = Array.isArray(data.events) ? data.events : []
      setDanmakuEvents(events)
      if (events.length === 0) {
        const emptyMsg = '该分片没有弹幕数据。'
        setError(emptyMsg)
        return { ok: false, events: [], error: emptyMsg }
      }
      return { ok: true, events, error: '' }
    } catch (err) {
      if ((err as { name?: string; code?: string })?.name === 'CanceledError' || (err as { code?: string })?.code === 'ERR_CANCELED') {
        return { ok: false, events: [], error: '' }
      }
      const message =
        (err as { response?: { status?: number } })?.response?.status === 404
          ? '该分片没有弹幕数据。'
          : getApiErrorMessage(err, '弹幕数据加载失败。')
      setError(message)
      setDanmakuEvents([])
      return { ok: false, events: [], error: message }
    } finally {
      if (controllerRef.current === controller) {
        controllerRef.current = null
        setLoading(false)
      }
    }
  }, [])

  return { danmakuEvents, loading, error, loadTaskDanmaku, clear }
}
