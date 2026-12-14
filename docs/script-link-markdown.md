# Script link markers

Source view and `script.md` represent linked text using short HTML comment boundaries and a definition at the end of the document:

```markdown
<!--a:12345678-->linked text<!--/a:12345678--><!--animastory:1234567890abcdef1234567890abcdef:00000000-0000-0000-0000-000000000001:clip.mp4-->
```

The boundary reference is a unique prefix of the 32-digit link ID. The definition contains the full ID, the timeline clip UUID (or `none` for a legacy link), and the readable clip name with HTML escaping. Boundaries may cross or share positions, so overlapping ranges remain independent. HTML comments do not enter the stored script or narration. In Source, move both boundaries to change a range; remove the boundaries and definition to unlink. Incomplete marker edits stay in the editor until the marker set is valid. The collaboration state remains authoritative when reopening a project folder.
