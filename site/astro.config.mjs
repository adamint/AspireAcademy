// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import catppuccin from '@catppuccin/starlight';
import { lessonSlug, quizPath, tracks } from './src/lib/curriculum';

export default defineConfig({
  site: 'https://learnaspire.dev',
  trailingSlash: 'always',
  server: { port: Number(process.env.PORT) || 4321 },
  integrations: [
    starlight({
      title: 'Aspire Academy',
      description: 'Learn Aspire by building with it. A community project with practical challenges graded on your machine.',
      favicon: '/favicon.svg',
      social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/adamint/AspireAcademy' }],
      editLink: { baseUrl: 'https://github.com/adamint/AspireAcademy/edit/main/site/' },
      customCss: ['./src/styles/aspire.css', './src/styles/academy.css'],
      plugins: [catppuccin()],
      components: {
        SocialIcons: './src/components/HeaderActions.astro',
        MarkdownContent: './src/components/LessonContent.astro',
        Footer: './src/components/Footer.astro',
      },
      sidebar: [
        {
          label: 'Your progress',
          items: [
            { label: 'Dashboard', link: '/dashboard/' },
            { label: 'Leaderboard', link: '/leaderboard/' },
            { label: 'Get the tool', link: '/get-started/' },
          ],
        },
        ...tracks
          .filter((track) => track.lessons.length > 0)
          .map((track) => ({
            label: `${track.order}. ${track.title}`,
            items: [
              ...track.lessons.map((lesson) => lessonSlug(track.id, lesson)),
              ...(track.quiz ? [{ label: 'Quiz', link: quizPath(track.id) }] : []),
            ],
          })),
      ],
    }),
  ],
});
