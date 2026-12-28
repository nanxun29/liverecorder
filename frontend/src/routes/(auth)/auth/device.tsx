import { createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'
import { AuthDevicePage } from '@/features/auth/device'

const searchSchema = z.object({
  code: z.string().optional(),
})

export const Route = createFileRoute('/(auth)/auth/device')({
  validateSearch: searchSchema,
  component: function AuthDeviceRoute() {
    const { code } = Route.useSearch()
    return <AuthDevicePage userCode={code ?? ''} />
  },
})
