import * as React from "react";
import {
    Badge,
    Body1,
    Body1Strong,
    Button,
    Caption1,
    Card,
    Dropdown,
    Field,
    Option,
    Spinner,
    Table,
    TableBody,
    TableCell,
    TableHeader,
    TableHeaderCell,
    TableRow,
    makeStyles,
    tokens,
} from "@fluentui/react-components";
import { PlannedRecord, SubmissionSummary, TestRuleResult, statusKey } from "../shared/contracts";
import { TraceDetails } from "../shared/TraceDetails";
import { ErrorBar, SafeText, Section, errorText, formatDateTime, useAsync, useServices } from "../shared/ui";
import { MessageList } from "./StepCard";

const useStyles = makeStyles({
    body: { display: "flex", flexDirection: "column", gap: "12px" },
    picker: { display: "flex", gap: "8px", alignItems: "end", flexWrap: "wrap" },
    dropdown: { minWidth: "320px" },
    note: { color: tokens.colorNeutralForeground3 },
    summary: { display: "flex", gap: "8px", alignItems: "center", flexWrap: "wrap" },
    records: { display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(280px, 1fr))", gap: "12px" },
    record: { backgroundColor: tokens.colorNeutralBackground2 },
    heading: { margin: "8px 0 0 0", fontSize: tokens.fontSizeBase300 },
});

function submissionText(s: SubmissionSummary, status: string): string {
    return [s.senderEmail?.trim() ? s.senderEmail : s.name, formatDateTime(s.receivedOn), status].filter(Boolean).join(" · ");
}

/** Dry run of the draft rule against one real submission. Changes nothing. */
export function TestPanel(props: { definition: string; webFormId: string | null; ruleId: string | null }): React.ReactElement {
    const { t, api } = useServices();
    const styles = useStyles();
    const { webFormId } = props;
    const submissions = useAsync(webFormId ? () => api.listSubmissions(webFormId) : null, [api, webFormId]);
    const [selected, setSelected] = React.useState<string>("");
    const [running, setRunning] = React.useState(false);
    const [error, setError] = React.useState<string | null>(null);
    const [result, setResult] = React.useState<{ result: TestRuleResult; definition: string; submissionId: string } | null>(null);

    const list = submissions.value ?? [];
    const current = list.find((s) => s.id === selected);

    const run = () => {
        if (!selected) return;
        const definition = props.definition;
        void (async () => {
            setRunning(true);
            setError(null);
            try {
                const r = await api.testRule({ definition, webFormId, submissionId: selected, ruleId: props.ruleId });
                setResult({ result: r, definition, submissionId: selected });
            } catch (e) {
                setError(errorText(e));
            } finally {
                setRunning(false);
            }
        })();
    };

    return (
        <Section title={t("Test_Title")}>
            <div className={styles.body}>
                <Caption1 className={styles.note}>{t("Test_Note")}</Caption1>
                {!webFormId ? (
                    <Body1>{t("Test_NoWebForm")}</Body1>
                ) : submissions.error ? (
                    <ErrorBar>{t("Test_LoadError", submissions.error)}</ErrorBar>
                ) : (
                    <div className={styles.picker}>
                        <Field label={t("Test_Submission")}>
                            <Dropdown
                                className={styles.dropdown}
                                placeholder={submissions.loading ? t("Loading") : list.length ? t("Test_Pick") : t("Test_NoSubmissions")}
                                disabled={submissions.loading || list.length === 0}
                                value={current ? submissionText(current, t(statusKey(current.status))) : ""}
                                selectedOptions={selected ? [selected] : []}
                                onOptionSelect={(_, data) => setSelected(data.optionValue ?? "")}
                            >
                                {list.map((s) => {
                                    const text = submissionText(s, t(statusKey(s.status)));
                                    return (
                                        <Option key={s.id} value={s.id} text={text}>
                                            {text}
                                        </Option>
                                    );
                                })}
                            </Dropdown>
                        </Field>
                        <Button appearance="primary" disabled={!selected || running} onClick={run}>
                            {t("Test_Run")}
                        </Button>
                        {running && <Spinner size="tiny" label={t("Test_Running")} />}
                    </div>
                )}
                {error && <ErrorBar>{t("Test_Error", error)}</ErrorBar>}
                {result && <TestResultView result={result.result} stale={result.definition !== props.definition || result.submissionId !== selected} />}
            </div>
        </Section>
    );
}

function TestResultView(props: { result: TestRuleResult; stale: boolean }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const r = props.result;
    const records = r.records ?? [];
    return (
        <div className={styles.body} aria-live="polite">
            {props.stale && <ErrorBar intent="info">{t("Test_Stale")}</ErrorBar>}
            <div className={styles.summary}>
                <Badge appearance="filled" color={r.matched ? "success" : "warning"}>
                    {t(r.matched ? "Test_Matched" : "Test_NotMatched")}
                </Badge>
                {r.status !== null && r.status !== undefined && (
                    <Badge appearance="tint" color="informative">
                        {t("Test_Status", t(statusKey(r.status)))}
                    </Badge>
                )}
            </div>
            {r.outcome && (
                <Body1Strong>
                    <SafeText value={r.outcome} />
                </Body1Strong>
            )}
            <MessageList messages={{ errors: r.errors, warnings: r.warnings }} />
            {records.length > 0 && (
                <>
                    <h4 className={styles.heading}>{t("Test_Records")}</h4>
                    <div className={styles.records}>
                        {records.map((record, i) => (
                            <RecordCard key={i} record={record} />
                        ))}
                    </div>
                </>
            )}
            {r.trace && (
                <>
                    <h4 className={styles.heading}>{t("Test_Trace")}</h4>
                    <TraceDetails trace={r.trace} />
                </>
            )}
        </div>
    );
}

function RecordCard(props: { record: PlannedRecord }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const { record } = props;
    const values = record.values ?? [];
    const isLink = record.action === "link";
    return (
        <Card className={styles.record} size="small">
            <div className={styles.summary}>
                <Badge appearance="outline" color={isLink ? "informative" : "success"}>
                    {t(isLink ? "Test_Link" : "Test_Create")}
                </Badge>
                <Caption1>{record.tableLabel}</Caption1>
            </div>
            <Body1Strong>{record.label?.trim() ? record.label : t("Test_NoLabel")}</Body1Strong>
            {values.length > 0 && (
                <Table size="extra-small" aria-label={t("Test_ValuesOf", record.tableLabel, record.label ?? "")}>
                    <TableHeader>
                        <TableRow>
                            <TableHeaderCell>{t("Test_Column")}</TableHeaderCell>
                            <TableHeaderCell>{t("Test_Value")}</TableHeaderCell>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {values.map((v) => (
                            <TableRow key={v.column}>
                                <TableCell>{v.label}</TableCell>
                                <TableCell>
                                    <SafeText value={v.value} />
                                </TableCell>
                            </TableRow>
                        ))}
                    </TableBody>
                </Table>
            )}
        </Card>
    );
}
