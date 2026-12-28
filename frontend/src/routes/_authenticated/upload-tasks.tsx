import { createFileRoute } from '@tanstack/react-router'
import { UploadTasksPage } from '@/features/upload-tasks'

export const Route = createFileRoute('/_authenticated/upload-tasks')({
  component: UploadTasksPage,
})
