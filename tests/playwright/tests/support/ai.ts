/**
 * True when the app runs with a model-backed AI provider (AI_PROVIDER in .env is not RuleBased). A model words its
 * answers differently every time, so the tests then check what must always hold (shape, label, limits, safety).
 */
export const liveAi = (process.env['AI_PROVIDER'] ?? 'RuleBased') !== 'RuleBased';

/**
 * Tests that need the AI to actually answer are skipped against a live provider unless AI_LIVE_TESTS=1 is set: a free
 * key allows only a few calls a minute, and a burst of parallel tests would be refused and fall back. When you do
 * set it, run one file at a time (npx playwright test ai-assist --workers=1). In CI the provider is RuleBased and
 * every test runs.
 */
export const skipModelAnswers = liveAi && process.env['AI_LIVE_TESTS'] !== '1';
export const skipModelReason = 'Needs the AI to answer; set AI_LIVE_TESTS=1 and use --workers=1 to run it against a live provider.';
