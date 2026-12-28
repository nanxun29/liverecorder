import { createFileRoute } from '@tanstack/react-router'
import { RecordTasksPage } from '@/features/record-tasks'

export const Route = createFileRoute('/_authenticated/record-tasks/')({
  component: RecordTasksPage,
})
