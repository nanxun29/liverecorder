import { ensurePreviewSession } from '@/utils/devPreview'

// Must run before any module (auth store / router) reads localStorage during evaluation.
ensurePreviewSession()
