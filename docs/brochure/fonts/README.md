# Fonts

Plus Jakarta Sans, the typeface used in the app (`Infin8.Coapp.UI/wwwroot/fonts/`), licensed under the SIL Open Font
License 1.1 (Copyright 2020 The Plus Jakarta Sans Project Authors, https://github.com/tokotype/PlusJakartaSans).

The app ships *variable* woff2 files. Chrome writes variable fonts into a PDF as Type 3 glyphs, which some press
preflight checks reject, so these are **static** TrueType instances (weights 400, 500, 600, 700, 800) made from the
app's files with fontTools:

    from fontTools.varLib import instancer
    instancer.instantiateVariableFont(TTFont(src), {'wght': w}, updateFontNames=True).save(dst)

`-latin` covers Basic Latin and punctuation; `-latin-ext` adds the rupee sign (₹) and other extended characters.
`brochure.css` maps each file with `unicode-range`.
