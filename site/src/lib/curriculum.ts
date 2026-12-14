import fs from 'node:fs';
import path from 'node:path';
import YAML from 'yaml';

export const curriculumRoot = path.resolve(process.cwd(), '../curriculum');

export interface Lesson {
  id: string;
  title: string;
  order: number;
  challenge?: string;
}

export interface Challenge {
  id: string;
  title: string;
  lesson?: string;
  principles: string[];
  files: string[];
}

interface TrackDefinition {
  id: string;
  order: number;
  title: string;
  summary: string;
  folder: string;
}

export interface Track extends TrackDefinition {
  lessons: Lesson[];
  challenges: Challenge[];
}

interface Principle {
  id: string;
  title: string;
  summary: string;
}

const read = (file: string) => YAML.parse(fs.readFileSync(path.join(curriculumRoot, file), 'utf8'));
const entries = (dir: string) => fs.existsSync(dir) ? fs.readdirSync(dir).sort() : [];

export const tracks: Track[] = (read('tracks.yaml').tracks as TrackDefinition[])
  .sort((a, b) => a.order - b.order)
  .map((track) => {
    const root = path.join(curriculumRoot, 'tracks', track.folder);
    const lessonDir = path.join(root, 'lessons');
    const lessons = entries(lessonDir).filter((file) => file.endsWith('.md')).map((file) => {
      const source = fs.readFileSync(path.join(lessonDir, file), 'utf8');
      const metadata = YAML.parse(source.match(/^---\r?\n([\s\S]*?)\r?\n---(?:\r?\n|$)/)?.[1] ?? '') ?? {};
      return {
        id: file.slice(0, -3),
        title: metadata.title ?? file.slice(0, -3),
        order: metadata.order ?? (Number.parseInt(file, 10) || 0),
        challenge: metadata.challenge,
      };
    }).sort((a, b) => a.order - b.order);

    const challengeDir = path.join(root, 'challenges');
    const challenges = entries(challengeDir).flatMap((dir) => {
      const folder = path.join(challengeDir, dir);
      const definition = path.join(folder, 'challenge.yaml');
      if (!fs.existsSync(definition)) return [];
      const { id, title, lesson, principles = [] } = YAML.parse(fs.readFileSync(definition, 'utf8'));
      const solution = path.join(folder, 'solution');
      const files = fs.existsSync(solution)
        ? fs.readdirSync(solution, { recursive: true, withFileTypes: true })
          .filter((entry) => entry.isFile() && entry.name !== 'AcademyFixtures.cs')
          .map((entry) => path.relative(solution, path.join(entry.parentPath, entry.name)).split(path.sep).join('/')).sort()
        : [];
      return [{ id, title, lesson, principles, files }];
    });

    const title = track.id === 'polyglot' ? 'JS and Python services (C# AppHost)' : track.title;
    return { ...track, title, lessons, challenges };
  });

export const principles: Principle[] = read('principles.yaml').principles;

export const lessonSlug = (trackId: string, lessonId: string) => `tracks/${trackId}/${lessonId}`;
export const lessonHref = (trackId: string, lessonId: string) => `/${lessonSlug(trackId, lessonId)}/`;
export const trackHref = (trackId: string) => `/tracks/${trackId}/`;
export const trackReady = (track: Track) => track.lessons.length > 0 && track.challenges.length > 0;
export const trackLabel = (track: Track) => ({
  basics: 'Basics', operate: 'Operate', integrations: 'Integrations', config: 'Configuration',
  resilience: 'Resilience', observability: 'Observability', testing: 'Testing', ai: 'AI',
  polyglot: 'JS/Python · C# AppHost', deploy: 'Deploy', extending: 'Extending', capstone: 'Capstone',
}[track.id] ?? track.title);

export function trackRequirements(track: Track): string[] {
  if (track.id === 'deploy') return ['Docker running with Docker Compose.'];
  return [
    ...(track.order >= 3 ? ['A running container runtime.'] : []),
    ...(track.id === 'polyglot' ? ['Node.js 20.19+ or 22.12+.', 'Python 3.11+ with pip and venv.'] : []),
    ...(track.id === 'ai' ? ['No model API key or cloud account needed.'] : []),
  ];
}

export const lessonLinks = tracks.flatMap((track) => track.lessons.map((lesson) => ({
  key: `${track.id}/${lesson.id}`,
  title: lesson.title,
  href: lessonHref(track.id, lesson.id),
  trackId: track.id,
  challenge: challengeForLesson(track, lesson)?.id,
})));

export function challengeForLesson(track: Track, lesson: Lesson) {
  return track.challenges.find((challenge) => lesson.challenge ? challenge.id === lesson.challenge : challenge.lesson === lesson.id);
}

export const firstLabScaffold = 'aspire init --language csharp';
