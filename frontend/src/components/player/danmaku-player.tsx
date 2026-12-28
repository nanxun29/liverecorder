import { useEffect, useRef, useState } from 'react'
import { createDanmakuEngine, type DanmakuEngine } from '@/danmakuEngine'
import type { DanmakuEvent } from '@/types'
import { cn } from '@/lib/utils'

export function DanmakuPlayer({
  videoSrc,
  danmakuEvents,
  autoplay = false
}: {
  videoSrc: string
  danmakuEvents: DanmakuEvent[]
  autoplay?: boolean
}) {
  const videoRef = useRef<HTMLVideoElement | null>(null)
  const overlayRef = useRef<HTMLDivElement | null>(null)
  const engineRef = useRef<DanmakuEngine | null>(null)
  const isPlayingRef = useRef(false)
  const [isPlaying, setIsPlaying] = useState(false)
  const [hasError, setHasError] = useState(false)
  const [errorMessage, setErrorMessage] = useState('')

  // A new video source starts from a clean slate.
  useEffect(() => {
    setHasError(false)
    setErrorMessage('')
    setIsPlaying(false)
    isPlayingRef.current = false
  }, [videoSrc])

  useEffect(() => {
    const video = videoRef.current
    const overlay = overlayRef.current
    if (!video || !overlay) {
      return
    }

    engineRef.current?.destroy()
    const engine = createDanmakuEngine(video, danmakuEvents, overlay)
    engineRef.current = engine
    if (isPlayingRef.current) {
      engine.start()
    }

    return () => {
      engine.destroy()
      if (engineRef.current === engine) {
        engineRef.current = null
      }
    }
  }, [videoSrc, danmakuEvents])

  function handlePlay() {
    isPlayingRef.current = true
    setIsPlaying(true)
    engineRef.current?.start()
  }

  function handlePause() {
    isPlayingRef.current = false
    setIsPlaying(false)
    engineRef.current?.stop()
  }

  function handleSeeking() {
    engineRef.current?.stop()
  }

  function handleSeeked() {
    if (isPlayingRef.current) {
      engineRef.current?.start()
    }
  }

  function handleEnded() {
    isPlayingRef.current = false
    setIsPlaying(false)
    engineRef.current?.stop()
  }

  function handleVideoError() {
    setHasError(true)
    setErrorMessage('视频加载失败，请刷新预览票据后重试。')
  }

  function handleLoadedMetadata() {
    setHasError(false)
    setErrorMessage('')
  }

  return (
    <div
      className={cn(
        'danmaku-player relative w-full overflow-hidden rounded-xl bg-[#09121d] shadow-md',
        hasError && 'has-error'
      )}
    >
      {hasError && (
        <div className='danmaku-player__error absolute inset-0 z-20 flex items-center justify-center bg-[#09121d]/92 p-6 text-center text-sm text-amber-300'>
          <p>{errorMessage}</p>
        </div>
      )}

      <video
        key={videoSrc}
        ref={videoRef}
        src={videoSrc}
        autoPlay={autoplay}
        className='danmaku-player__video block max-h-[min(72vh,560px)] w-full bg-[#09121d]'
        controls
        preload='auto'
        crossOrigin='anonymous'
        onPlay={handlePlay}
        onPause={handlePause}
        onSeeking={handleSeeking}
        onSeeked={handleSeeked}
        onEnded={handleEnded}
        onError={handleVideoError}
        onLoadedMetadata={handleLoadedMetadata}
      />

      <div
        ref={overlayRef}
        className={cn(
          'danmaku-player__overlay pointer-events-none absolute inset-0 z-10 overflow-hidden',
          !isPlaying && !hasError && 'is-paused'
        )}
      />
    </div>
  )
}
