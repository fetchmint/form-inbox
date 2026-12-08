import { ValidationMessage } from "../shared/contracts";

export interface Messages {
    errors: ValidationMessage[];
    warnings: ValidationMessage[];
}

export const NO_MESSAGES: Messages = { errors: [], warnings: [] };

/** The cards a validation path can point at, e.g. "main.mappings[0]" → "main". */
export const CARDS = ["when", "spam", "contact", "account", "main", "attachments", "owner", "finish"] as const;

export function rootOf(path: string): string {
    return path.split(/[.[]/)[0];
}

function filter(messages: Messages, keep: (path: string) => boolean): Messages {
    return { errors: messages.errors.filter((m) => keep(m.path)), warnings: messages.warnings.filter((m) => keep(m.path)) };
}

/** Messages for a row ("main.mappings[2]") or anything below it. */
export function forRow(messages: Messages, rowPath: string): Messages {
    return filter(messages, (p) => p === rowPath || p.startsWith(`${rowPath}.`) || p.startsWith(`${rowPath}[`));
}

/** Messages for a card that don't belong to one of its existing rows. */
export function forCard(messages: Messages, card: string, rowPaths: string[]): Messages {
    return filter(messages, (p) => rootOf(p) === card && !rowPaths.some((r) => p === r || p.startsWith(`${r}.`) || p.startsWith(`${r}[`)));
}

/** Messages that don't point at any card: shown at the top. */
export function forTop(messages: Messages): Messages {
    return filter(messages, (p) => !(CARDS as readonly string[]).includes(rootOf(p)));
}
