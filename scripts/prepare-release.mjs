// Writes a release version into every file that names it: the version of the server, and the published Docker images
// in the Compose files and guides (Phase 152). Also moves the images from their former names to the new ones.
//   node scripts/prepare-release.mjs 2.0.0
// A release candidate sets only the version of the server: people install from the files on master, and they keep the
// last finished release.
// Commit the result, but push it only when the images are on Docker Hub (docker/hub/README.md).
import { existsSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';

const version = process.argv[2] ?? '';
const root = resolve(process.argv[3] ?? join(import.meta.dirname, '..'));
if (!/^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$/.test(version)) {
  console.error('Usage: node scripts/prepare-release.mjs <version>, for example 2.0.0 or 2.0.0-rc.1');
  process.exit(1);
}
if (Number(version.split('.')[0]) < 2) {
  console.error('Versions before 2.0 were published under the former names. This script is for 2.0 and later.');
  process.exit(1);
}

const images = /(?:ikemyle\/knocktwice|audorix\/ruentis)-(api|web)(:\d+\.\d+\.\d+(?:-[0-9A-Za-z.]+)?)?/g;
const files = [
  'docker/compose.quickstart.yaml', 'docker/compose.production.yaml', 'docker/.env.production.example',
  'docs/deployment-docker.md', 'docs/quick-start-docker.md', 'README.md',
];

function change(file, update) {
  const path = join(root, file);
  const before = readFileSync(path, 'utf8');
  const after = update(before);
  if (after === before) return console.log(`unchanged  ${file}`);
  writeFileSync(path, after);
  console.log(`changed    ${file}`);
}

const candidate = version.includes('-');
// The quick start of 2.0 lets people choose the database, which 1.2.1 does not know. Until 2.0 is out, the file waits
// next to the one that people download.
const quickStart = join(root, 'docker/compose.quickstart.yaml');
const nextQuickStart = join(root, 'docker/compose.quickstart.2.0.yaml');
if (!candidate && existsSync(nextQuickStart)) {
  renameSync(nextQuickStart, quickStart);
  console.log('replaced   docker/compose.quickstart.yaml');
}
for (const file of candidate ? [] : files) {
  change(file, (text) => {
    if (!text.match(images)) throw new Error(`${file} names no Docker image any more. Update the list in this script.`);
    return text.replace(images, (_, part, tag) => `audorix/ruentis-${part}${tag ? `:${version}` : ''}`);
  });
}
change('Directory.Build.props', (text) => {
  if (!/<Version>[^<]+<\/Version>/.test(text)) throw new Error('Directory.Build.props has no <Version>.');
  return text.replace(/<Version>[^<]+<\/Version>/, `<Version>${version}</Version>`);
});
console.log(candidate
  ? `\nThe server is now ${version}. The Compose files and guides keep naming the last finished release.`
  : `\nPublished images are now ${version}. Still by hand: CHANGELOG.md and the tags in docker/hub/.`);
