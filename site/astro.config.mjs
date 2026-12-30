import { defineConfig } from "astro/config";
import starlight from "@astrojs/starlight";
import { codeUrl } from "./lumen.settings.mjs";

// GitHub fills these in when it publishes, so the site works under any repository name.
const { SITE_ORIGIN: site, SITE_BASE: base } = process.env;

export default defineConfig({
  site: site || undefined,
  base: base || "/",
  trailingSlash: "always",
  integrations: [
    starlight({
      title: "Lumen",
      description: "Lumen is a free Windows app that puts your Meross lights, Google Cast music, the weather, movies and TV on one touchscreen for the wall.",
      favicon: "/favicon.svg",
      customCss: ["./src/styles/lumen.css"],
      social: [{ icon: "github", label: "Lumen on GitHub", href: codeUrl }],
      tableOfContents: { minHeadingLevel: 2, maxHeadingLevel: 2 },
      components: {
        ThemeProvider: "./src/components/ThemeProvider.astro",
        ThemeSelect: "./src/components/Nothing.astro",
        SiteTitle: "./src/components/SiteTitle.astro",
        PageTitle: "./src/components/PageTitle.astro",
      },
      expressiveCode: {
        defaultProps: { wrap: true },
        themes: ["dark-plus"],
        useStarlightUiThemeColors: false,
        styleOverrides: {
          borderRadius: "8px",
          borderColor: "rgb(255 255 255 / 0.09)",
          codeBackground: "rgb(0 0 0 / 0.42)",
          codeFontSize: "0.9rem",
          frames: {
            shadowColor: "transparent",
            terminalBackground: "rgb(0 0 0 / 0.42)",
            terminalTitlebarBackground: "rgb(0 0 0 / 0.42)",
            terminalTitlebarBorderBottomColor: "rgb(255 255 255 / 0.07)",
            editorTabBarBackground: "rgb(0 0 0 / 0.42)",
            editorActiveTabBackground: "transparent",
            editorActiveTabIndicatorTopColor: "transparent",
            editorActiveTabIndicatorBottomColor: "#60CDFF",
            editorTabBarBorderBottomColor: "rgb(255 255 255 / 0.07)",
          },
        },
      },
      sidebar: [
        { label: "Home", link: "/" },
        {
          label: "Get going",
          items: [
            { label: "Install Lumen", slug: "install" },
            { label: "Set up your lights", slug: "set-up-lights" },
          ],
        },
        {
          label: "Themes",
          items: [
            { label: "Make a theme", slug: "make-a-theme" },
            { label: "Theme recipes", slug: "theme-recipes" },
            { label: "What a theme can change", slug: "theme-limits" },
            { label: "Every theme setting", slug: "theme-reference" },
          ],
        },
        {
          label: "Under the hood",
          items: [
            { label: "How lights work", slug: "how-lights-work" },
            { label: "Add a light brand", slug: "add-a-light-brand" },
            { label: "Change Lumen itself", slug: "change-lumen" },
          ],
        },
      ],
    }),
  ],
});
