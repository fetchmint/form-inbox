import * as React from "react";
import { Body1, Caption1, Card, Subtitle2, Switch, makeStyles, mergeClasses, tokens, useId } from "@fluentui/react-components";
import { Mark, useServices } from "../shared/ui";
import { Messages } from "./messages";

const useStyles = makeStyles({
    card: { display: "flex", flexDirection: "column", gap: "12px" },
    off: { backgroundColor: tokens.colorNeutralBackground2 },
    header: { display: "flex", alignItems: "flex-start", gap: "12px" },
    number: {
        flexShrink: 0,
        width: "28px",
        height: "28px",
        borderRadius: tokens.borderRadiusCircular,
        backgroundColor: tokens.colorBrandBackground,
        color: tokens.colorNeutralForegroundOnBrand,
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        fontWeight: tokens.fontWeightSemibold,
    },
    numberOff: { backgroundColor: tokens.colorNeutralBackground5, color: tokens.colorNeutralForeground3 },
    titles: { flexGrow: 1, display: "flex", flexDirection: "column", gap: "2px" },
    heading: { margin: 0 },
    description: { color: tokens.colorNeutralForeground3 },
    messages: { listStyleType: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: "4px" },
    message: { display: "flex", gap: "6px", alignItems: "baseline" },
    error: { color: tokens.colorPaletteRedForeground1 },
    warning: { color: tokens.colorPaletteDarkOrangeForeground1 },
});

/** One card of the rule: When, or a numbered Then step that can be switched on and off. */
export function StepCard(props: {
    /** Badge text: "?" for When, 1–7 for the steps. */
    badge: string;
    title: string;
    description: string;
    /** Omit for cards that are always on. */
    on?: boolean;
    onToggle?: (on: boolean) => void;
    disabled?: boolean;
    messages: Messages;
    children?: React.ReactNode;
}): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const id = useId("step");
    const on = props.on ?? true;
    return (
        <Card className={mergeClasses(styles.card, !on && styles.off)} role="region" aria-labelledby={id}>
            <div className={styles.header}>
                <span className={mergeClasses(styles.number, !on && styles.numberOff)} aria-hidden="true">
                    {props.badge}
                </span>
                <div className={styles.titles}>
                    <Subtitle2 as="h3" id={id} className={styles.heading}>
                        {props.title}
                    </Subtitle2>
                    <Caption1 className={styles.description}>{props.description}</Caption1>
                </div>
                {props.onToggle && (
                    <Switch
                        checked={on}
                        disabled={props.disabled}
                        label={on ? t("On") : t("Off")}
                        aria-label={t("UseStep", props.title)}
                        onChange={(_, data) => props.onToggle?.(data.checked)}
                    />
                )}
            </div>
            <MessageList messages={props.messages} />
            {on && props.children}
        </Card>
    );
}

/** Errors (✗) and warnings (!) as plain text lines. */
export function MessageList(props: { messages: Messages }): React.ReactElement | null {
    const { t } = useServices();
    const styles = useStyles();
    const { errors, warnings } = props.messages;
    if (errors.length === 0 && warnings.length === 0) return null;
    return (
        <ul className={styles.messages}>
            {errors.map((m, i) => (
                <li key={`e${i}`} className={mergeClasses(styles.message, styles.error)}>
                    <Mark state="error" label={t("Error")} />
                    <Body1>{m.message}</Body1>
                </li>
            ))}
            {warnings.map((m, i) => (
                <li key={`w${i}`} className={mergeClasses(styles.message, styles.warning)}>
                    <Mark state="warn" label={t("Warning")} />
                    <Body1>{m.message}</Body1>
                </li>
            ))}
        </ul>
    );
}
