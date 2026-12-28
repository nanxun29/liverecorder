import { createFileRoute } from '@tanstack/react-router'
import { RecordTaskDetailPage } from '@/features/record-task-detail'

export const Route = createFileRoute('/_authenticated/record-tasks/$id')({
  component: function RecordTaskDetailRoute() {
    const { id } = Route.useParams()
    return <RecordTaskDetailPage id={id} />
  },
})
