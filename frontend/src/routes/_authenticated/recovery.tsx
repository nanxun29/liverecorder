import { createFileRoute } from '@tanstack/react-router'
import { RecoveryPage } from '@/features/recovery'

export const Route = createFileRoute('/_authenticated/recovery')({
  component: RecoveryPage,
})
