import { createFileRoute } from '@tanstack/react-router'
import { TranscodeTasksPage } from '@/features/transcode-tasks'

export const Route = createFileRoute('/_authenticated/transcode-tasks')({
  component: TranscodeTasksPage,
})
