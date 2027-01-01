import { EMOJI } from '@/week/emoji'

// Searching every emoji by its name and keywords, like a phone's emoji keyboard does. The list comes from the
// emojibase-data package (Unicode's own names, plus the keywords CLDR gives each emoji: ☕ is "hot beverage",
// with "coffee", "tea", "morning"…). It's big, so it's only fetched the first time an emoji panel opens.

type Entry = {
  emoji: string
  // Every word it can be found by: its name's words and its keywords (plus ours, for the hand-picked ones).
  words: string[]
  // Its name's words, which count for more than keywords.
  nameWords: Set<string>
  // Unicode's order (smileys first, then people, animals, food…), for ties.
  order: number
  // One of our hand-picked common ones (see emoji.ts): a small boost, so everyday picks come first.
  common: boolean
}

type CompactEmoji = { unicode: string; label: string; tags?: string[]; group?: number; order?: number }

const splitWords = (text: string) => text.toLowerCase().split(/[\s,:.()'"’-]+/).filter(Boolean)

let loading: Promise<Entry[]> | null = null

// The searchable list (fetched once, then kept).
export function loadEmojiIndex(): Promise<Entry[]> {
  loading ??= import('emojibase-data/en/compact.json').then(({ default: all }) => {
    const ours = new Map(EMOJI.map(([emoji, words]) => [emoji, words.split(' ')]))
    return (all as CompactEmoji[])
      // Group 2 is skin-tone and hair swatches, and entries with no group are lone letters for flags: not picks.
      // Emoji that start with a letter (ℹ️) aren't accepted by the server as a choice's emoji.
      .filter((e) => e.group !== undefined && e.group !== 2 && !/^\p{L}/u.test(e.unicode))
      .map((e) => {
        const nameWords = splitWords(e.label)
        const extra = ours.get(e.unicode) ?? []
        return {
          emoji: e.unicode,
          words: [...new Set([...nameWords, ...(e.tags ?? []).flatMap(splitWords), ...extra])],
          nameWords: new Set(nameWords),
          order: e.order ?? Number.MAX_SAFE_INTEGER,
          common: ours.has(e.unicode),
        }
      })
  })
  return loading
}

// The best matches for what's been typed, best first (at most `limit`). Every typed word has to match the start of
// one of the emoji's words ("cof" finds ☕, "open book" finds 📖). A whole-word match beats a partial one, a match
// in the name beats one in the keywords, and the hand-picked common ones get a small boost.
export function searchEmoji(index: Entry[], text: string, limit: number): string[] {
  const typed = splitWords(text)
  if (typed.length === 0) return []
  const scored: { emoji: string; score: number; order: number }[] = []
  for (const entry of index) {
    let score = entry.common ? 1 : 0
    let all = true
    for (const word of typed) {
      let best = 0
      for (const w of entry.words) {
        if (!w.startsWith(word)) continue
        const points = (w === word ? 4 : 2) + (entry.nameWords.has(w) ? 2 : 0)
        if (points > best) best = points
      }
      if (best === 0) {
        all = false
        break
      }
      score += best
    }
    if (all) scored.push({ emoji: entry.emoji, score, order: entry.order })
  }
  scored.sort((a, b) => b.score - a.score || a.order - b.order)
  return scored.slice(0, limit).map((s) => s.emoji)
}
