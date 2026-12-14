interface LessonLink {
  key: string;
  title: string;
  href: string;
  trackId: string;
}

const lastLessonKey = 'aspire-academy-last-lesson';

export function rememberLesson(key: string) {
  try {
    localStorage.setItem(lastLessonKey, key);
  } catch {
    // The lesson still works if browser storage is disabled.
  }
}

export function lastLesson(lessons: LessonLink[]) {
  try {
    const key = localStorage.getItem(lastLessonKey);
    return lessons.find((lesson) => lesson.key === key);
  } catch {
    return undefined;
  }
}
