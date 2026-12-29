import { createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'
import { LiveRoomsPage } from '@/features/live-rooms'

const searchSchema = z.object({
  action: z.string().optional(),
  q: z.string().optional(),
})

export const Route = createFileRoute('/_authenticated/live-rooms')({
  validateSearch: searchSchema,
  component: LiveRoomsPage,
})
