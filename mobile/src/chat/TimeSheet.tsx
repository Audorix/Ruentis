import DateTimePicker, { DateTimePickerAndroid } from '@react-native-community/datetimepicker';
import { useEffect, useState } from 'react';
import { Modal, Platform, Pressable, ScrollView, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { presetTimes } from '@shared/planningTimes';
import { LinkButton, PrimaryButton } from '@/components';
import { language, planningTexts as texts, t } from '@/i18n';
import { usePalette } from '@/theme';
import { useAfterSheet } from './useAfterSheet';

const dayMs = 24 * 60 * 60 * 1000;
const inAnHour = () => new Date(Date.now() + 60 * 60 * 1000);

/** Phase 145: when to send a message or be reminded of one: the web app's quick times, or any with the phone's own pickers. */
export function TimeSheet({ title, visible, start, days = 365, onPick, onClose }: {
  title: string;
  visible: boolean;
  /** Where the pickers begin; in an hour when absent. */
  start?: Date;
  /** How far ahead the server allows. */
  days?: number;
  onPick: (at: Date) => void;
  onClose: () => void;
}) {
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const open = useAfterSheet(visible);
  /** iPhones show their picker in the sheet; null until it is asked for. */
  const [own, setOwn] = useState<Date | null>(null);
  useEffect(() => {
    if (!visible) setOwn(null);
  }, [visible]);
  const range = { minimumDate: new Date(), maximumDate: new Date(Date.now() + days * dayMs) };
  const pick = (at: Date) => {
    onClose();
    onPick(at);
  };

  const ask = () => {
    const begin = start && start.getTime() > Date.now() ? start : inAnHour();
    if (Platform.OS !== 'android') {
      setOwn(begin);
      return;
    }
    onClose();
    // Android asks for the day first, then for the time.
    DateTimePickerAndroid.open({
      value: begin,
      mode: 'date',
      ...range,
      onValueChange: (_day, day) =>
        DateTimePickerAndroid.open({
          value: at(day, begin),
          mode: 'time',
          onValueChange: (_time, time) => onPick(at(day, time)),
        }),
    });
  };

  return (
    <Modal visible={open && visible} transparent animationType="slide" onRequestClose={onClose}>
      <Pressable accessibilityLabel={t.close} onPress={onClose} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
      <View accessibilityViewIsModal style={{ backgroundColor: palette.bg, paddingTop: 16, paddingBottom: insets.bottom + 8, borderTopLeftRadius: 16, borderTopRightRadius: 16 }}>
        <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 18, fontWeight: '700', paddingHorizontal: 20, paddingBottom: 8 }}>
          {title}
        </Text>
        {own ? (
          <View style={{ paddingHorizontal: 16, gap: 8 }}>
            <DateTimePicker value={own} mode="datetime" display="spinner" locale={language} textColor={palette.text} {...range} onValueChange={(_event, value) => setOwn(value)} />
            <PrimaryButton title={texts.set} onPress={() => pick(own)} />
          </View>
        ) : (
          <ScrollView style={{ flexGrow: 0 }} bounces={false}>
            {presetTimes().map((choice) => (
              <TimeRow key={choice.key} label={texts.presets[choice.key]} time={choice.at.toLocaleString(language, { weekday: 'short', hour: '2-digit', minute: '2-digit' })} onPress={() => pick(choice.at)} />
            ))}
            <TimeRow label={`${texts.customTime}…`} onPress={ask} />
          </ScrollView>
        )}
        <LinkButton title={t.cancel} onPress={onClose} />
      </View>
    </Modal>
  );
}

/** The day of one date with the time of another. */
export function at(day: Date, time: Date): Date {
  return new Date(day.getFullYear(), day.getMonth(), day.getDate(), time.getHours(), time.getMinutes());
}

function TimeRow({ label, time, onPress }: { label: string; time?: string; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      style={({ pressed }) => ({ flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'space-between', gap: 8, paddingVertical: 14, paddingHorizontal: 20, backgroundColor: pressed ? palette.surface : 'transparent' })}
    >
      <Text style={{ color: palette.text, fontSize: 16 }}>{label}</Text>
      {time && <Text style={{ color: palette.muted, fontSize: 15 }}>{time}</Text>}
    </Pressable>
  );
}
