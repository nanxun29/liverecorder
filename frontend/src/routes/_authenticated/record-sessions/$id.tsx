import { createFileRoute } from '@tanstack/react-router'
import { RecordSessionDetailPage } from '@/features/record-session-detail'

export const Route = createFileRoute('/_authenticated/record-sessions/$id')({
  component: function RecordSessionDetailRoute() {
    const { id } = Route.useParams()
    return <RecordSessionDetailPage id={id} />
  },
})
