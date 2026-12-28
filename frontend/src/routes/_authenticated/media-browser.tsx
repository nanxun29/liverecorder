import { createFileRoute } from '@tanstack/react-router'
import { MediaBrowserPage } from '@/features/media-browser'

export const Route = createFileRoute('/_authenticated/media-browser')({
  component: MediaBrowserPage,
})
