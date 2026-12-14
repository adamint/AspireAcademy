import type { ProfileState } from './api';

export interface LessonLink {
  key: string;
  title: string;
  href: string;
  trackId: string;
  challenge?: string;
}

const lastLessonKey = 'aspire-academy-last-lesson';

export function rememberLesson(key: string) {
  try {
    localStorage.setItem(lastLessonKey, key);
  } catch {
    // The lesson still works if browser storage is disabled.
  }
}

function lastLesson(lessons: LessonLink[]) {
  try {
    const key = localStorage.getItem(lastLessonKey);
    return lessons.find((lesson) => lesson.key === key);
  } catch {
    return undefined;
  }
}

export function nextLesson(lessons: LessonLink[], state: ProfileState) {
  if (state.kind !== 'signed-in') return lastLesson(lessons);
  const completed = new Set(state.profile.lessons);
  const passed = new Set(state.profile.challenges);
  return lessons.find(({ key, challenge }) => !completed.has(key) || (challenge && !passed.has(challenge)));
}
