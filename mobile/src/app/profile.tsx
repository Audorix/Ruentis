import { Redirect, Stack } from 'expo-router';
import { useState } from 'react';
import { KeyboardAvoidingView, Platform, ScrollView, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { requestCameraPermissionsAsync } from 'expo-image-picker';
import type { CurrentUserResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { allowed } from '@/chat/permissions';
import { CopyrightNotice, ErrorText, Field, NoticeText, OutlineButton, PrimaryButton } from '@/components';
import { Face } from '@/Face';
import { accountTexts, errorText, fieldError, profileTexts, t } from '@/i18n';
import { discardPicture, profilePicture } from '@/profilePicture';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Your name, Display ID and photo (Phase 143), as on the web. */
export default function ProfileScreen() {
  const { api, user, setUser, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [name, setName] = useState(user?.displayName ?? '');
  const [handle, setHandle] = useState(user?.handle ?? '');
  const [busy, setBusy] = useState<'details' | 'photo' | null>(null);
  const [failure, setFailure] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);
  if (!user || !api) return <Redirect href="/" />;

  const run = async (kind: 'details' | 'photo', action: () => Promise<CurrentUserResponse | null>) => {
    setBusy(kind);
    setFailure(null);
    setSaved(false);
    try {
      const next = await action();
      if (!next) return;
      setUser(next);
      setSaved(true);
      if (kind === 'details') {
        setName(next.displayName);
        setHandle(next.handle ?? '');
      }
    } catch (error) {
      setFailure(error);
    } finally {
      setBusy(null);
    }
  };

  const save = () => {
    const changed = handle.trim().replace(/^@/, '').toLowerCase() !== (user.handle ?? '');
    void run('details', () => knockTwice.saveProfile(api, name.trim(), changed ? handle.trim() : undefined));
  };
  const photo = (from: 'library' | 'camera') =>
    run('photo', async () => {
      if (from === 'camera' && !(await allowed(requestCameraPermissionsAsync, t.cameraDenied))) return null;
      const picture = await profilePicture(from);
      if (!picture) return null;
      try {
        return await knockTwice.savePhoto(api, picture);
      } finally {
        discardPicture(picture);
      }
    });

  const nameError = fieldError(failure, 'displayName', 'display_name');
  const handleError = fieldError(failure, 'handle', 'handle_');
  const help = { color: palette.muted, fontSize: 13 };
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: profileTexts.title }} />
      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, gap: 12, paddingBottom: insets.bottom + 16 }}>
        <View style={{ alignItems: 'center', gap: 6 }}>
          <Face user={user} size={96} />
          <Text style={{ color: palette.text, fontSize: 18, fontWeight: '700' }}>{user.displayName}</Text>
          <Text style={help}>{user.email}</Text>
        </View>
        <OutlineButton title={t.profile.choosePhoto} disabled={!!busy} onPress={() => void photo('library')} />
        <OutlineButton title={t.camera} disabled={!!busy} onPress={() => void photo('camera')} />
        {(user.avatar.photoUrl || user.avatar.generatedStyle) && (
          <OutlineButton title={profileTexts.photo.useInitials} disabled={!!busy} onPress={() => void run('photo', () => knockTwice.useInitials(api))} />
        )}
        <Text style={help}>{profileTexts.visible}</Text>

        <Field label={t.profile.name} value={name} onChangeText={setName} autoComplete="name" textContentType="name" maxLength={80} />
        {nameError && <ErrorText>{nameError}</ErrorText>}
        <Text style={help}>{profileTexts.details.nameHint}</Text>
        {/* Older servers have no Display ID. */}
        {user.handle !== undefined && (
          <>
            <Field label={profileTexts.details.handle} value={handle} onChangeText={setHandle} autoCapitalize="none" autoCorrect={false} maxLength={31} />
            {handleError && <ErrorText>{handleError}</ErrorText>}
            <Text style={help}>{profileTexts.details.handleHint}</Text>
          </>
        )}
        <PrimaryButton title={profileTexts.details.save} busy={busy !== null} disabled={!name.trim()} onPress={save} />
        <NoticeText>{saved ? accountTexts.saved : null}</NoticeText>
        {failure !== null && !nameError && !handleError && <ErrorText>{errorText(failure)}</ErrorText>}
        <CopyrightNotice hidden={brandingRemoved} />
      </ScrollView>
    </KeyboardAvoidingView>
  );
}
