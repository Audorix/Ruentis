import { View } from 'react-native';
import { ConversationList } from '@/chat/ConversationList';
import { VersionNotice } from '@/VersionGate';

/** The chat list. */
export default function ConversationsScreen() {
  return (
    <View style={{ flex: 1 }}>
      <VersionNotice />
      <ConversationList />
    </View>
  );
}
