import * as React from "react";
import { Badge, Body1, makeStyles, tokens } from "@fluentui/react-components";
import { Trace } from "./contracts";
import { Mark, SafeText, useServices } from "./ui";

const useStyles = makeStyles({
    root: { display: "flex", flexDirection: "column", gap: "8px" },
    list: { listStyleType: "none", margin: "4px 0 0 0", padding: "0 0 0 8px", display: "flex", flexDirection: "column", gap: "4px" },
    row: { display: "flex", gap: "8px", alignItems: "baseline", flexWrap: "wrap" },
    steps: { margin: 0, paddingLeft: "18px" },
    muted: { color: tokens.colorNeutralForeground3 },
});

/** Rules with their conditions (✓/✗) and the steps taken. Also used by the rule designer's test panel. */
export function TraceDetails(props: { trace: Trace }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const rules = props.trace.rules ?? [];
    const steps = props.trace.steps ?? [];
    return (
        <div className={styles.root}>
            {rules.length === 0 && <Body1 className={styles.muted}>{t("NoRulesEvaluated")}</Body1>}
            {rules.map((rule, i) => (
                <div key={rule.ruleId ?? i}>
                    <div className={styles.row}>
                        <Body1 style={{ fontWeight: 600 }}>{rule.name}</Body1>
                        <Badge appearance="tint" color={rule.matched ? "success" : "subtle"}>
                            {t(rule.matched ? "Matched" : "NotMatched")}
                        </Badge>
                    </div>
                    <ul className={styles.list}>
                        {(rule.conditions ?? []).length === 0 && <li className={styles.muted}>{t("NoConditions")}</li>}
                        {(rule.conditions ?? []).map((c, j) => (
                            <li key={j} className={styles.row}>
                                <Mark state={c.result ? "ok" : "error"} label={t(c.result ? "ConditionTrue" : "ConditionFalse")} />
                                <SafeText value={c.text} />
                            </li>
                        ))}
                    </ul>
                </div>
            ))}
            {steps.length > 0 && (
                <ol className={styles.steps}>
                    {steps.map((s, i) => (
                        <li key={i}>
                            <SafeText value={s} />
                        </li>
                    ))}
                </ol>
            )}
        </div>
    );
}
