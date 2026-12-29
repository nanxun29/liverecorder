import { createFileRoute, redirect } from '@tanstack/react-router'
import { z } from 'zod'
import { useAuthStore } from '@/stores/auth-store'
import { LoginPage } from '@/features/auth/login'

const searchSchema = z.object({
  returnUrl: z.string().optional(),
  ssoError: z.string().optional(),
})

export const Route = createFileRoute('/(auth)/login')({
  validateSearch: searchSchema,
  beforeLoad: () => {
    if (useAuthStore.getState().token) {
      throw redirect({ to: '/' })
    }
  },
  component: function LoginRoute() {
    const { returnUrl, ssoError } = Route.useSearch()
    return <LoginPage returnUrl={returnUrl} skipAutoRedirect={ssoError === '1'} />
  },
})
