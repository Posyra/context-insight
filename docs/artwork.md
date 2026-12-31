# Context Insight artwork

The [day cover](images/intro.png) and [night cover](images/intro-dark.png) are two 2172 × 724 illustrations made with the built-in OpenAI image generation tool. The kitten from [Framelet](https://github.com/Posyra/framelet) has put down its camera and opened a notebook. A magnifier, a ring chart and the same coastal horizon connect the two projects. The compact [SVG icon](../Assets/Icon.svg) places our ginger and cream kitten inside a segmented usage ring.

## Daylight

The [Framelet day cover](https://github.com/Posyra/framelet/blob/main/docs/images/intro.png) supplied the style and character reference.

> Use case: ads-marketing. Make a sister banner for the other product in this exact series. The reference is the style and illustration guide. Preserve its wide panoramic 3:1 ratio at 2172 × 724, mint sky, low arc of coastal grass and daisies, watercolor-gouache texture, breezy light, character design and left-aligned dark ocean-teal rounded typography. Replace the left wordmark completely with the exact text “Context Insight” in one bold, readable line sized to fit the left 53%, with a smaller second line “for Everywhere” (lowercase w), keeping the two lines visually balanced. Those are the only two lines of writing in the image. On the right the same adorable white kitten with apricot patches and tied mint green neckerchief looks curiously through a gold-rimmed magnifying glass at a large open pale cream notebook on the grass. Its one paw holds the handle of the magnifying glass over part of a chart. The notebook shows a simple neatly illustrated mint and peach and lilac donut chart on the left page and a rising sparkline with little pastel columns on the right page. No writing, labels or numbers inside the notebook. A pair of small chat bubbles, a golden sparkle, and a pastel bookmark. Replace the camera photo, tram, brackets and pin entirely with the notebook motif. Show ocean, a little lighthouse and a few sailboats on the horizon. Single cohesive, premium, cute, quietly joyful stationery illustration, with tidy margins and attractive whitespace. No literal UI or additional logos. Full bleed.

## Blue hour

The day cover supplied the composition and the [Framelet night cover](https://github.com/Posyra/framelet/blob/main/docs/images/intro-dark.png) supplied the lighting reference.

> Use case: lighting-weather. First image is the edit target. Deliver the DARK theme version of the first image, the Context Insight banner. Keep exactly its 3:1 panorama size, kitten holding a gold magnifying glass, open book with two pastel charts, lighthouse on the coast, matching graphic gouache texture. Preserve perfectly the two text lines: “Context Insight” in luminous warm ivory and below it “for Everywhere” in light mint; Everywhere has a lowercase w. Keep a clear space between Context and Insight. Second image is ONLY the color and lighting reference. Match its beautiful midnight-blue sky, turquoise ocean at night, a crescent moon over the type, warm window lights in the houses, glowing fireflies, tiny stars, golden lighthouse beam, softly rim-lit kitten and book. Keep readability excellent. No borrowing the wordmark, tram, camera, or postcard from the second image. Only the text “Context Insight” and “for Everywhere”. No extra writing or seals, no UI. Full bleed.

## Reproduce the examples

The gallery uses real Everywhere and Avalonia controls with generated sessions and usage records. The fixture [renders Home](../tests/ContextInsight.Proof/HomeExamples.cs) inside the original template, including the Star, Sponsor and dismiss controls. The [chat tests](../tests/ContextInsight.Proof/DrawerChecks.cs) expand the request summary and exercise the sidebar. No production profile, clipboard, desktop capture or private conversation is used.

The [subagent fixture](../tests/ContextInsight.Proof/SubagentChecks.cs) follows two requests to the same agent. It captures the [combined usage card](examples/agents.png), the [read-only conversation](examples/agent-detail.png) and the [native sidebar start page](examples/agent-launchers.png) with a draft still in the main composer.

The following commands build a disposable profile, render both languages, check the mod and stage the selected examples in `docs/images` and `docs/examples`.

```sh
./proof.sh --dashboard --integration --bundle --examples
./proof.sh --integration --english
python3 -m build.examples
cp proof-out/chat-usage-attachment-en.png docs/examples/usage-attachment.png
cp proof-out/chat-usage-attachment-zh-Hans.png docs/examples/usage-attachment.zh-Hans.png
```

## Companion view

The [English](examples/chatlet.png) and [Simplified Chinese](examples/chatlet.zh-Hans.png) captures come from [Chatlet’s isolated host gallery](https://github.com/Posyra/chatlet/tree/main/tests/Chatlet.Proof). Run `./proof.sh --examples` there and copy the `examples/insights` language pair. The scene uses the Chatlet lighthouse artwork, offline fixtures and real mod controls. It contains no personal desktop, clipboard or conversation data.
