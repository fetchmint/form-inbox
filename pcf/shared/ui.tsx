import * as React from "react";
import { Card, FluentProvider, MessageBar, MessageBarBody, Link, Subtitle2, webLightTheme, makeStyles, tokens, useId } from "@fluentui/react-components";
import type { DataverseApi } from "./dataverse";
import { english } from "./english.generated";

/** Reads a resx string; `{0}`, `{1}` are replaced by the arguments. */
export type Strings = (key: string, ...args: (string | number)[]) => string;

/**
 * Strings for one control. Without a resx for the user's language the platform returns the key itself;
 * then the English text is used, so the control never shows raw keys.
 */
export function createStrings(resources: ComponentFramework.Resources, control: string): Strings {
    const fallback = english[control] ?? {};
    return (key, ...args) => {
        const found = resources.getString(key);
        const text = found && found !== key ? found : fallback[key] ?? key;
        return args.reduce<string>((s, arg, i) => s.split(`{${i}}`).join(String(arg)), text);
    };
}

export interface Services {
    t: Strings;
    api: DataverseApi;
}

const ServicesContext = React.createContext<Services | null>(null);

export function useServices(): Services {
    const services = React.useContext(ServicesContext);
    if (!services) throw new Error("Services missing");
    return services;
}

const useShellStyles = makeStyles({
    root: {
        fontFamily: tokens.fontFamilyBase,
        color: tokens.colorNeutralForeground1,
        backgroundColor: "transparent",
        width: "100%",
        boxSizing: "border-box",
    },
});

/**
 * Root of every control: the Fluent theme plus the services. Dialogs, menus, popovers, tooltips and
 * listboxes portal out of the DOM tree but stay inside this provider in the React tree, so Fluent
 * applies the same theme to them.
 */
export function Shell(props: { services: Services; style?: React.CSSProperties; children?: React.ReactNode }): React.ReactElement {
    const styles = useShellStyles();
    return (
        <FluentProvider theme={webLightTheme} className={styles.root} style={props.style}>
            <ServicesContext.Provider value={props.services}>{props.children}</ServicesContext.Provider>
        </FluentProvider>
    );
}

export function ErrorBar(props: { children: React.ReactNode; intent?: "error" | "warning" | "info" | "success" }): React.ReactElement {
    return (
        <MessageBar intent={props.intent ?? "error"} layout="multiline">
            <MessageBarBody>{props.children}</MessageBarBody>
        </MessageBar>
    );
}

export type CheckState = "ok" | "warn" | "error" | "info";

const MARKS: Record<CheckState, { glyph: string; color: string }> = {
    ok: { glyph: "✓", color: tokens.colorPaletteGreenForeground1 },
    warn: { glyph: "!", color: tokens.colorPaletteDarkOrangeForeground1 },
    error: { glyph: "✗", color: tokens.colorPaletteRedForeground1 },
    info: { glyph: "–", color: tokens.colorNeutralForeground3 },
};

/** ✓ / ! / ✗ with an accessible name (e.g. "OK", "Problem"). */
export function Mark(props: { state: CheckState; label: string }): React.ReactElement {
    const mark = MARKS[props.state];
    return (
        <span role="img" aria-label={props.label} title={props.label} style={{ color: mark.color, fontWeight: 700, display: "inline-block", minWidth: "1.2em", textAlign: "center" }}>
            {mark.glyph}
        </span>
    );
}

export function errorText(e: unknown): string {
    return e instanceof Error ? e.message : String(e);
}

/** Renders text; only values that start with https:// become links. Never interprets HTML. */
export function SafeText(props: { value: string }): React.ReactElement {
    if (/^https:\/\/\S+$/i.test(props.value.trim())) {
        return (
            <Link href={props.value.trim()} target="_blank" rel="noopener noreferrer">
                {props.value}
            </Link>
        );
    }
    return <span style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{props.value}</span>;
}

export function formatDateTime(iso: string | null | undefined): string {
    if (!iso) return "";
    const date = new Date(iso);
    return isNaN(date.getTime()) ? iso : date.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
}

export function formatSize(bytes: number | null | undefined): string {
    if (bytes === null || bytes === undefined) return "";
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
    return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

/** Parses JSON from a column; returns undefined for empty or invalid text. */
export function tryParse<T>(text: string | null | undefined): T | undefined {
    if (!text?.trim()) return undefined;
    try {
        return JSON.parse(text) as T;
    } catch {
        return undefined;
    }
}

/** Calls the effect with the latest value after it stopped changing for `ms` milliseconds. */
export function useDebounced<T>(value: T, ms: number): T {
    const [debounced, setDebounced] = React.useState(value);
    React.useEffect(() => {
        const handle = setTimeout(() => setDebounced(value), ms);
        return () => clearTimeout(handle);
    }, [value, ms]);
    return debounced;
}

const useSectionStyles = makeStyles({
    heading: { margin: 0 },
});

/** A titled card that is also a labelled landmark region. */
export function Section(props: { title: string; className?: string; actions?: React.ReactNode; children: React.ReactNode }): React.ReactElement {
    const id = useId("section");
    const styles = useSectionStyles();
    return (
        <Card className={props.className} role="region" aria-labelledby={id}>
            <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 8 }}>
                <Subtitle2 as="h2" id={id} className={styles.heading}>
                    {props.title}
                </Subtitle2>
                {props.actions}
            </div>
            {props.children}
        </Card>
    );
}

export interface AsyncState<T> {
    value?: T;
    error?: string;
    loading: boolean;
}

/** Runs `load` when the dependencies change; ignores results of superseded runs. Pass null to skip. */
export function useAsync<T>(load: (() => Promise<T>) | null, deps: React.DependencyList): AsyncState<T> {
    const [state, setState] = React.useState<AsyncState<T>>({ loading: !!load });
    React.useEffect(() => {
        if (!load) {
            setState({ loading: false });
            return;
        }
        let active = true;
        setState((s) => ({ value: s.value, loading: true }));
        void (async () => {
            try {
                const value = await load();
                if (active) setState({ value, loading: false });
            } catch (e) {
                if (active) setState({ error: errorText(e), loading: false });
            }
        })();
        return () => {
            active = false;
        };
    }, deps);
    return state;
}
