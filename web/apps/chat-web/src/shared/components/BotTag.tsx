import { useTranslation } from 'react-i18next';
import type { UserSummary } from '../api/contracts';

/** Phase 170: beside every name that belongs to a program, not a person. Phase 96: "AI" when an AI answers. */
export function BotTag({ user }: { user: UserSummary | null | undefined }) {
  const { t } = useTranslation();
  return user?.bot ? <span className="cx-tag cx-bot-tag">{t(user.ai ? 'conversations.ai' : 'conversations.bot')}</span> : null;
}
