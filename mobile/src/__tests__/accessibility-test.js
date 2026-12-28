const { readdirSync, readFileSync } = require('node:fs');
const { join } = require('node:path');
const theme = require('@/theme');

/** Phase 146: what can be checked about screen readers and colours without a phone. */
const root = join(__dirname, '..');
const pages = readdirSync(root, { recursive: true }).filter((name) => name.endsWith('.tsx'));

/** The start tags of a component, with their attributes. */
function tags(source, component) {
  const found = [];
  for (const match of source.matchAll(new RegExp(`<${component}\\b`, 'g'))) {
    let depth = 0;
    let end = match.index;
    for (; end < source.length; end++) {
      if (source[end] === '{') depth++;
      else if (source[end] === '}') depth--;
      else if (source[end] === '>' && depth === 0) break;
    }
    found.push(source.slice(match.index, end));
  }
  return found;
}

test('screen readers hear what every control is', () => {
  const silent = pages.flatMap((page) => {
    const source = readFileSync(join(root, page), 'utf8');
    return [
      ...tags(source, 'Pressable').filter((tag) => !tag.includes('accessibilityRole') && !tag.includes('accessible={false}')),
      ...tags(source, 'TextInput').filter((tag) => !tag.includes('accessibilityLabel')),
      // On its own a switch says only "on" or "off": SwitchRow names it.
      ...(page === 'components.tsx' ? [] : tags(source, 'Switch')),
    ].map((tag) => `${page}: ${tag.slice(0, 80)}`);
  });
  expect(pages.length).toBeGreaterThan(50);
  expect(silent).toEqual([]);
});

const light = (hex) => {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255).map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const contrast = (a, b) => {
  const [high, low] = [light(a), light(b)].sort((x, y) => y - x);
  return (high + 0.05) / (low + 0.05);
};

test.each(['lightPalette', 'darkPalette', 'privatePalette'])('text can be read on every background: %s', (name) => {
  const palette = theme[name];
  const weak = [
    ...['text', 'muted', 'primary', 'danger'].flatMap((text) => ['bg', 'surface', 'mine', 'note'].map((back) => [text, back])),
    ['onPrimary', 'primary'],
    ['onDanger', 'danger'],
  ].filter(([text, back]) => contrast(palette[text], palette[back]) < 4.5);
  expect(weak).toEqual([]);
});
