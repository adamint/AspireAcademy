import { defineCollection } from 'astro:content';
import { z } from 'astro/zod';
import { glob } from 'astro/loaders';
import { docsSchema } from '@astrojs/starlight/schema';
import { curriculumRoot, lessonSlug, tracks } from './lib/curriculum';

// Lessons live in curriculum/tracks/<folder>/lessons/*.md and become /tracks/<track id>/<lesson>/.
export const collections = {
  docs: defineCollection({
    loader: glob({
      base: `${curriculumRoot}/tracks`,
      pattern: tracks.map((track) => `${track.folder}/lessons/*.md`),
      generateId: ({ entry }) => {
        const [folder, , file] = entry.split('/');
        return lessonSlug(tracks.find((track) => track.folder === folder)!.id, file.replace(/\.md$/, ''));
      },
    }),
    schema: docsSchema({
      extend: z.object({
        order: z.number().optional(),
        challenge: z.string().optional(),
        xp: z.number().default(20),
      }),
    }),
  }),
};
