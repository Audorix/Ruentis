import { useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Animated, Image, PanResponder, View, type NativeTouchEvent } from 'react-native';
import { doubleTapped, fitted, pinched, unzoomed, within, type Point, type Size, type Zoom } from '@/mediaRules';

/**
 * The picture is laid out this much larger than the screen and shown smaller. The phone reads it in
 * the size of its layout: sharp when enlarged, without keeping a very large photo in memory whole.
 */
const detail = 2;

/** Phase 139: a picture that fills the screen; two fingers or a double tap enlarge it, one finger moves it. */
export function ZoomablePicture({ uri, name, screen, active, onZoomed, onFailed }: {
  uri: string;
  name: string;
  screen: Size;
  /** False once another picture is in front: it goes back to its normal size. */
  active: boolean;
  /** While enlarged or held with two fingers, the viewer must not go to the next picture. */
  onZoomed: (zoomed: boolean) => void;
  onFailed: () => void;
}) {
  const [loading, setLoading] = useState(true);
  const shown = useRef<Size>(screen);
  const zoom = useRef<Zoom>(unzoomed);
  const values = useRef({ scale: new Animated.Value(1 / detail), x: new Animated.Value(0), y: new Animated.Value(0) }).current;
  const tell = useRef(onZoomed);
  tell.current = onZoomed;

  const show = useMemo(
    () => (next: Zoom, animated = false) => {
      zoom.current = within(next, shown.current, screen);
      const { scale, x, y } = zoom.current;
      if (animated) {
        const to = (value: Animated.Value, toValue: number) => Animated.timing(value, { toValue, duration: 180, useNativeDriver: false });
        Animated.parallel([to(values.scale, scale / detail), to(values.x, x), to(values.y, y)]).start();
      } else {
        values.scale.setValue(scale / detail);
        values.x.setValue(x);
        values.y.setValue(y);
      }
    },
    [screen, values],
  );

  useEffect(() => {
    if (!active) show(unzoomed);
  }, [active, show]);

  const responder = useMemo(() => {
    const point = (touch: NativeTouchEvent): Point => ({ x: touch.pageX - screen.width / 2, y: touch.pageY - screen.height / 2 });
    let fingers = 0;
    let from: Point[] = [];
    let before = unzoomed;
    let moved = false;
    let lastTap: { at: number; point: Point } | null = null;
    const start = (touches: readonly NativeTouchEvent[]) => {
      fingers = Math.min(2, touches.length);
      from = touches.slice(0, 2).map(point);
      before = zoom.current;
      if (fingers === 2) {
        moved = true;
        tell.current(true);
      }
    };
    return PanResponder.create({
      onStartShouldSetPanResponder: () => true,
      onMoveShouldSetPanResponderCapture: (_, gesture) => gesture.numberActiveTouches === 2 || zoom.current.scale > 1,
      onPanResponderTerminationRequest: () => fingers < 2 && zoom.current.scale === 1,
      onShouldBlockNativeResponder: () => fingers === 2 || zoom.current.scale > 1,
      onPanResponderGrant: (event) => {
        moved = false;
        start(event.nativeEvent.touches);
      },
      onPanResponderMove: (event, gesture) => {
        const { touches } = event.nativeEvent;
        if (Math.min(2, touches.length) !== fingers) start(touches); // a finger more or less: goes on from here
        if (Math.hypot(gesture.dx, gesture.dy) > 8) moved = true;
        const to = touches.slice(0, 2).map(point);
        if (to.length === 2) show(pinched(before, [from[0]!, from[1]!], [to[0]!, to[1]!]));
        else if (to.length === 1 && before.scale > 1) show({ scale: before.scale, x: before.x + to[0]!.x - from[0]!.x, y: before.y + to[0]!.y - from[0]!.y });
      },
      onPanResponderRelease: (event) => {
        fingers = 0;
        if (!moved) {
          const at = point(event.nativeEvent);
          if (lastTap && event.nativeEvent.timestamp - lastTap.at < 300 && Math.hypot(at.x - lastTap.point.x, at.y - lastTap.point.y) < 40) {
            lastTap = null;
            show(doubleTapped(zoom.current, at), true);
          } else {
            lastTap = { at: event.nativeEvent.timestamp, point: at };
          }
        }
        tell.current(zoom.current.scale > 1);
      },
      onPanResponderTerminate: () => {
        fingers = 0;
        tell.current(zoom.current.scale > 1);
      },
    });
  }, [screen, show]);

  return (
    <View {...responder.panHandlers} style={{ width: screen.width, height: screen.height, overflow: 'hidden', alignItems: 'center', justifyContent: 'center' }}>
      <Animated.View style={{ width: screen.width * detail, height: screen.height * detail, transform: [{ translateX: values.x }, { translateY: values.y }, { scale: values.scale }] }}>
        <Image
          accessible
          accessibilityRole="image"
          accessibilityLabel={name}
          source={{ uri }}
          resizeMode="contain"
          resizeMethod="resize"
          onLoad={(event) => {
            setLoading(false);
            const { width, height } = event.nativeEvent.source;
            shown.current = fitted({ width, height }, screen);
          }}
          onError={() => {
            setLoading(false);
            onFailed();
          }}
          style={{ width: '100%', height: '100%' }}
        />
      </Animated.View>
      {loading && <ActivityIndicator color="#ffffff" size="large" style={{ position: 'absolute' }} />}
    </View>
  );
}
