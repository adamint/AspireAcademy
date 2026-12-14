// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import catppuccin from '@catppuccin/starlight';
import { lessonSlug, tracks } from './src/lib/curriculum';
import contentSecurityPolicy from './csp.mjs';

export default defineConfig({
  site: 'https://learnaspire.dev',
  trailingSlash: 'always',
  server: { port: Number(process.env.PORT) || 4321 },
  integrations: [
    starlight({
      title: 'Aspire Academy',
      description: 'Learn Aspire by building with it. A community project with practical challenges graded on your machine.',
      favicon: '/favicon.svg',
      disable404Route: true,
      social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/adamint/AspireAcademy' }],
      editLink: { baseUrl: 'https://github.com/adamint/AspireAcademy/edit/main/site/' },
      customCss: ['./src/styles/aspire.css', './src/styles/academy.css'],
      plugins: [catppuccin()],
      components: {
        Header: './src/components/Header.astro',
        Hero: './src/components/HomeHero.astro',
        Sidebar: './src/components/Sidebar.astro',
        MarkdownContent: './src/components/LessonContent.astro',
        Footer: './src/components/Footer.astro',
      },
      sidebar: tracks.flatMap((track) => track.lessons.map((lesson) => lessonSlug(track.id, lesson.id))),
    }),
    contentSecurityPolicy(),
  ],
});
