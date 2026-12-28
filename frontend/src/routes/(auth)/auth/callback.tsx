import { createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'
import { AuthCallbackPage } from '@/features/auth/callback'

const searchSchema = z.object({
  returnUrl: z.string().optional(),
})

export const Route = createFileRoute('/(auth)/auth/callback')({
  validateSearch: searchSchema,
  component: function AuthCallbackRoute() {
    const { returnUrl } = Route.useSearch()
    return <AuthCallbackPage fallbackReturnUrl={returnUrl} />
  },
})
