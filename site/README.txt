Lumen's docs

The website that explains how Lumen works. It's made with Starlight (https://starlight.astro.build/).

Change a page

Every page is a text file in src/content/docs. The prompts for AI agents are in src/prompts. Edit one to change what the page says.

See it on your computer

You need Node (https://nodejs.org/) 22 or later. Run these in this folder.

npm install
npm run dev

The files people download

They're packed from downloads-src, examples and ../themes/starter into public/downloads. After changing one, run python tools/downloads.py.

Where the parts come from

- The pictures of Lumen are its own designs with a sample home. The other drawings are made by code in src/components.
- The backgrounds are drawn with the same maths as the app's, by tools/backdrops.py.
- Icons are Microsoft's Fluent System Icons, under the MIT licence.
- The font is Selawik by Microsoft, under the SIL Open Font License. Both licences are in licences.
