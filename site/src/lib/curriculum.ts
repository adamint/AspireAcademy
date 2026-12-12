// Reads curriculum/ at build time. The tool and the API read the same files.
import fs from 'node:fs';
import path from 'node:path';
import YAML from 'yaml';

// Builds run from site/, so curriculum/ is a sibling. import.meta.url isn't stable once Astro bundles this module.
export const curriculumRoot = path.resolve(process.cwd(), '../curriculum') + path.sep;

export interface Track {
  id: string;
  order: number;
  title: string;
  summary: string;
  folder: string;
  lessons: string[];
  challenges: { id: string; title: string; xp: number }[];
}

export interface Achievement {
  id: string;
  title: string;
  description: string;
  icon: string;
}

const read = (file: string) => YAML.parse(fs.readFileSync(path.join(curriculumRoot, file), 'utf8'));

export const tracks: Track[] = read('tracks.yaml').tracks.map((track: Omit<Track, 'lessons' | 'challenges'>) => {
  const lessonDir = path.join(curriculumRoot, 'tracks', track.folder, 'lessons');
  const lessons = fs.existsSync(lessonDir)
    ? fs.readdirSync(lessonDir).filter((f) => f.endsWith('.md')).sort().map((f) => f.replace(/\.md$/, ''))
    : [];
  const challengeDir = path.join(curriculumRoot, 'tracks', track.folder, 'challenges');
  const challenges = fs.existsSync(challengeDir)
    ? fs.readdirSync(challengeDir).sort()
        .filter((d) => fs.existsSync(path.join(challengeDir, d, 'challenge.yaml')))
        .map((d) => {
          const { id, title, xp } = read(path.join('tracks', track.folder, 'challenges', d, 'challenge.yaml'));
          return { id, title, xp };
        })
    : [];
  return { ...track, lessons, challenges };
});

export const achievements: Achievement[] = read('achievements.yaml').achievements;

export const trackForFolder = (folder: string) => {
  const track = tracks.find((t) => t.folder === folder);
  if (!track) throw new Error(`curriculum/tracks/${folder} isn't listed in tracks.yaml`);
  return track;
};

export const lessonSlug = (trackId: string, lessonId: string) => `tracks/${trackId}/${lessonId}`;
