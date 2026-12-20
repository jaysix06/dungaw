# Copy and voice

How Melo's words are phrased. Every example below is a real string from the app (about 1,660 of them, translated into German, Spanish, French, Italian and Brazilian Portuguese).

**The voice in one line:** a calm friend who knows the app, says what will happen in plain words, and never makes you feel the app is shouting.

## The ten rules

1. **Sentence case everywhere.** Only the first word and proper nouns get capitals: "Colour background", "Recently played", "Pin to home". (A few older strings are Title Case, like "Bass Boost" on the equaliser; they are sediment, not the rule.)
2. **Buttons are verbs, or verb + object.** "Agree and continue", "Take the tour", "Start listening", "Pin to home", "Remove". The button says what happens when you press it, so it still makes sense read alone.
3. **The way out is a gentle phrase, not a refusal.** "Not now", "Skip the tour", "Cancel".
4. **Titles name the thing; subtitles say what it does or holds.** "Disable blur" / "Turns off the blur behind the player, lyrics and pages. Saves battery on older phones."
5. **Say the consequence, with numbers.** "%1$d tracks (%2$s) will be deleted from this device. You can download them again later."
6. **Talk to "you" and about "your" things.** "Your collection starts here", "Your Speed Dial", "Pin what you love".
7. **No blame, no alarm.** Errors say what didn't happen and what to do: "Couldn’t sign in. Check your details and connection."
8. **Short.** One line where one line will do; two sentences at most for a note.
9. **Real typography.** ’ “ ” … › × · and the true minus −.
10. **Proper nouns for features** so they can be pointed at: Speed Dial, Liquid Glass, AutoMix, Melo Together, For You.

## Patterns by job

### Confirmation alerts

Title = **the action as a question**, verb first. Body = **what will happen**, with numbers and whether it can be undone. Confirm button = **the verb from the title**.

| Title | Body |
|---|---|
| Remove all downloads? | %1$d tracks (%2$s) will be deleted from this device. You can download them again later. → confirm: **Remove** |
| Turn on bit-perfect output? | The DAC gets the music at full scale, and the phone’s volume buttons may stop working. Turn the DAC or amplifier down before you play. |
| Delete “%1$s” from your Spotify library? | (the title says where it is deleted from: this device, your Spotify library, your YouTube Music account) |
| Sign out of Spotify? | |
| Reset lyrics? | |

The title already asks the question, so the body states facts instead of asking again, including what to do to stay safe. (Two old strings still open with "Are you sure you want to…"; the newer pattern replaces them.)

### Errors

**"Couldn’t \<verb\> \<object\>. \<next step\>."**

- "Couldn’t translate these lyrics. Check your connection and try again."
- "Couldn’t make the share. Try again."
- "Couldn’t reach the Together server."

Name what failed in the user's terms (the lyrics, the share), not the system's (the request, the API).

### Progress

A present-tense verb, an object, and an ellipsis character: "Connecting to Spotify…", "Scanning this device…", "Preparing the radio…", "Finding a track…", "Loading episodes…".

### Results (toasts and snackbars)

Past tense, no subject, no exclamation mark: "Backup exported", "Removed from home", "“%1$s” deleted", "Dislike removed". Offer "Undo" when it can be undone.

### Empty states

A title that **invites** (not "No items") and a body that says **how to fill it**:

| Title | Body |
|---|---|
| Your collection starts here | Save music you love to find it here. |
| Find your next favourite | Play a song or save a playlist. Your music will appear here. |
| Nothing from these sources | Pick other sources or show them all. |

When the emptiness is someone else's, say so plainly: "YouTube Music has no podcast shelves available right now." A calm prompt for the player with nothing loaded: "Pick something to play".

### Settings

- **Title**: the thing being set, a noun phrase ("Cover colours", "Colour background") or a short imperative where the row is a switch for an action ("Disable blur").
- **Subtitle**: what it does, as a sentence starting with a verb or a description. "Paint album, playlist and artist pages in the colours of their cover." "Soft colour from the playing song behind every page."
- **Value at the end**: the chosen option's own name ("Liquid Glass", "Playing song", "90%", "10 dp").
- **Footnote under a group**: the side effect nobody would guess. "Your home screen may take a moment to show the new icon." "Music in these folders, and in the folders inside them, stays out of your Library. Files are never changed or deleted."
- **Paths** use the single right angle quote: "Settings › Privacy", "Settings › Appearance".

### Onboarding and tours

- Card titles in the second person, short: "Your Speed Dial", "Pin what you love", "Make Home yours", "You’re all set".
- Bodies explain **where** and **how**, naming the real control: "Open any album or playlist and choose Pin to home from its menu to keep it on your Speed Dial."
- Consent says exactly what is and isn't collected, and where to change it: "…Never track titles, artists, searches or account details. You can change this any time in Settings › Privacy."
- Steps count as "%1$d of %2$d".

### Counts and metadata

- Plurals are real plurals: "1 track lined up." / "6 tracks lined up."
- Metadata joins with a middle dot: "FLAC · 44.1 kHz · 1626 kbps", "Scan done · 3 new · 1 removed".
- Content descriptions (screen reader labels) name the action: "More options", "Add to favorites".

## Spelling

Melo's newer copy is British (colour, favourite, catalogue); older strings carried over from earlier code are American (color, customize). For your own product, **pick one and use it everywhere**; the mix is the part not to copy.

## Translations

Every string is a resource, never a literal in code, and a test keeps all languages in step. Translators keep the typographic apostrophe (French and Italian use ’, not ').

## Rewrite checklist

Run a label through these before shipping it:

- Is it sentence case?
- Could a button be read on its own and still say what it does?
- Does a destructive confirm repeat the title's verb, and does the body give the consequence in numbers?
- Does an error say what didn't happen and what to try next?
- Does an empty state say how to fill it?
- Are the apostrophes, quotes and ellipses the real characters?
- Would it fit on one line in a row at 360 dp?
