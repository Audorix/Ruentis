import { Stack } from 'expo-router';
import { Text, View } from 'react-native';
import { ConversationScreenList } from '@/chat/ConversationList';
import { t } from '@/i18n';
import { usePalette } from '@/theme';
import { TwoStepNotice } from '@/TwoStepGate';
import { VersionNotice } from '@/VersionGate';
import { useChatsBeside } from '@/wide';

/** The chat list; on a tablet, where it stands beside this page, a place for the chosen chat. */
export default function ConversationsScreen() {
  const beside = useChatsBeside();
  const palette = usePalette();
  return (
    <View style={{ flex: 1 }}>
      <VersionNotice />
      <TwoStepNotice />
      {beside ? (
        <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center', padding: 24, gap: 8 }}>
          <Stack.Screen options={{ title: '', headerRight: undefined }} />
          <Text style={{ color: palette.text, fontSize: 18, fontWeight: '600', textAlign: 'center' }}>{t.chooseChat}</Text>
          <Text style={{ color: palette.muted, textAlign: 'center' }}>{t.chooseChatHelp}</Text>
        </View>
      ) : (
        <ConversationScreenList />
      )}
    </View>
  );
}
