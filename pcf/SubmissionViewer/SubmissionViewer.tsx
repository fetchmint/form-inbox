import * as React from "react";
import {
    Badge,
    Body1,
    Caption1,
    Link,
    MessageBar,
    MessageBarBody,
    MessageBarTitle,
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
import { AttachmentInfo, CreatedRecord, Payload, SubmissionStatus, Trace, statusKey } from "../shared/contracts";
import { TraceDetails } from "../shared/TraceDetails";
import { ErrorBar, SafeText, Section, errorText, formatSize, tryParse, useAsync, useServices } from "../shared/ui";
import { isLogicalName, normalizeGuid } from "../shared/odata";

export interface SubmissionViewerProps {
    submissionId: string | null;
    payload: string | null;
    trace: string | null;
    outcome: string | null;
    createdRecords: string | null;
    status: number | null;
    /** Org URL for record links. */
    clientUrl: string;
}

const useStyles = makeStyles({
    root: { display: "flex", flexDirection: "column", gap: "12px", width: "100%" },
    header: { display: "flex", gap: "8px", alignItems: "center", flexWrap: "wrap" },
    list: { listStyleType: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: "6px" },
    row: { display: "flex", gap: "8px", alignItems: "baseline", flexWrap: "wrap" },
    values: { margin: 0, paddingLeft: "18px" },
    fieldName: { fontFamily: tokens.fontFamilyMonospace, overflowWrap: "anywhere" },
    muted: { color: tokens.colorNeutralForeground3 },
    pre: { whiteSpace: "pre-wrap", overflowWrap: "anywhere", fontFamily: tokens.fontFamilyMonospace, margin: 0 },
});

type BadgeColor = "brand" | "danger" | "important" | "informative" | "severe" | "subtle" | "success" | "warning";
const STATUS_COLORS: Record<number, BadgeColor> = {
    [SubmissionStatus.Receiving]: "informative",
    [SubmissionStatus.New]: "brand",
    [SubmissionStatus.Converting]: "brand",
    [SubmissionStatus.Converted]: "success",
    [SubmissionStatus.NeedsAttention]: "warning",
    [SubmissionStatus.Spam]: "subtle",
    [SubmissionStatus.Failed]: "danger",
};

/** Statuses whose outcome is a reason the user must read first. */
const REASON_INTENT: Record<number, "error" | "warning" | "info"> = {
    [SubmissionStatus.Failed]: "error",
    [SubmissionStatus.NeedsAttention]: "warning",
    [SubmissionStatus.Spam]: "info",
};

export function SubmissionViewer(props: SubmissionViewerProps): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const payload = tryParse<Payload>(props.payload);
    const trace = tryParse<Trace>(props.trace);
    const records = tryParse<CreatedRecord[]>(props.createdRecords);
    const reasonIntent = props.status !== null ? REASON_INTENT[props.status] : undefined;

    return (
        <div className={styles.root}>
            <div className={styles.header}>
                <Body1>{t("Status_Label")}</Body1>
                <Badge appearance="tint" color={(props.status !== null && STATUS_COLORS[props.status]) || "informative"}>
                    {t(statusKey(props.status))}
                </Badge>
            </div>
            {reasonIntent && props.outcome && (
                <MessageBar intent={reasonIntent} layout="multiline">
                    <MessageBarBody>
                        <MessageBarTitle>{t(`Reason_${props.status ?? ""}`)}</MessageBarTitle>
                        <SafeText value={props.outcome} />
                    </MessageBarBody>
                </MessageBar>
            )}
            <Section title={t("Section_Fields")}>
                <FieldsTable payload={payload} raw={props.payload} />
            </Section>
            <Section title={t("Section_Attachments")}>
                <Attachments submissionId={props.submissionId} payload={payload} />
            </Section>
            {!reasonIntent && props.outcome && (
                <Section title={t("Section_Outcome")}>
                    <Body1>
                        <SafeText value={props.outcome} />
                    </Body1>
                </Section>
            )}
            <Section title={t("Section_Records")}>
                <Records records={records} raw={props.createdRecords} clientUrl={props.clientUrl} />
            </Section>
            <Section title={t("Section_Trace")}>
                <TraceView trace={trace} raw={props.trace} />
            </Section>
        </div>
    );
}

function Invalid(props: { raw: string }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    return (
        <>
            <ErrorBar intent="warning">{t("InvalidJson")}</ErrorBar>
            <pre className={styles.pre}>{props.raw}</pre>
        </>
    );
}

function FieldsTable(props: { payload: Payload | undefined; raw: string | null }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    if (!props.payload) return props.raw?.trim() ? <Invalid raw={props.raw} /> : <Body1 className={styles.muted}>{t("NoPayload")}</Body1>;
    const entries = Object.entries(props.payload.fields ?? {});
    if (entries.length === 0) return <Body1 className={styles.muted}>{t("NoFields")}</Body1>;
    return (
        <Table size="small" aria-label={t("Section_Fields")}>
            <TableHeader>
                <TableRow>
                    <TableHeaderCell style={{ width: "30%" }}>{t("Col_Field")}</TableHeaderCell>
                    <TableHeaderCell>{t("Col_Value")}</TableHeaderCell>
                </TableRow>
            </TableHeader>
            <TableBody>
                {entries.map(([name, values]) => {
                    const list = Array.isArray(values) ? values.map(String) : [String(values)];
                    return (
                        <TableRow key={name}>
                            <TableCell className={styles.fieldName}>{name}</TableCell>
                            <TableCell>
                                {list.length === 1 && list[0].trim() === "" ? (
                                    <Caption1 className={styles.muted}>{t("EmptyValue")}</Caption1>
                                ) : list.length === 1 ? (
                                    <SafeText value={list[0]} />
                                ) : (
                                    <ul className={styles.values}>
                                        {list.map((v, i) => (
                                            <li key={i}>
                                                <SafeText value={v} />
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </TableCell>
                        </TableRow>
                    );
                })}
            </TableBody>
        </Table>
    );
}

function Attachments(props: { submissionId: string | null; payload: Payload | undefined }): React.ReactElement {
    const { t, api } = useServices();
    const styles = useStyles();
    const [notes, setNotes] = React.useState<AttachmentInfo[] | null>(null);
    const [error, setError] = React.useState<string | null>(null);
    const { submissionId } = props;

    React.useEffect(() => {
        if (!submissionId) return;
        let active = true;
        setNotes(null);
        setError(null);
        void (async () => {
            try {
                const result = await api.listAttachments(submissionId);
                if (active) setNotes(result);
            } catch (e) {
                if (active) setError(errorText(e));
            }
        })();
        return () => {
            active = false;
        };
    }, [api, submissionId]);

    // Before the record is saved (or when notes can't be read) fall back to the file list in the payload.
    const files: { key: string; name: string; type: string; size: number | null; field?: string }[] =
        notes?.map((n) => ({ key: n.id || n.fileName, name: n.fileName, type: n.mimeType ?? "", size: n.size })) ??
        (props.payload?.files ?? []).map((f) => ({ key: String(f.index), name: f.fileName, type: f.contentType, size: f.size, field: f.field }));
    if (submissionId && !notes && !error) return <Spinner size="tiny" label={t("LoadingAttachments")} />;
    return (
        <>
            {error && <ErrorBar intent="warning">{t("AttachmentsError", error)}</ErrorBar>}
            {files.length === 0 ? (
                <Body1 className={styles.muted}>{t("NoAttachments")}</Body1>
            ) : (
                <ul className={styles.list}>
                    {files.map((f) => {
                        const fieldName = f.field ?? props.payload?.files?.find((p) => p.fileName === f.name)?.field;
                        return (
                            <li key={f.key} className={styles.row}>
                                <Body1>{f.name}</Body1>
                                <Caption1 className={styles.muted}>{[f.type, formatSize(f.size), fieldName ? t("FromField", fieldName) : ""].filter(Boolean).join(" · ")}</Caption1>
                            </li>
                        );
                    })}
                </ul>
            )}
        </>
    );
}

function Records(props: { records: CreatedRecord[] | undefined; raw: string | null; clientUrl: string }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    if (!props.records) return props.raw?.trim() ? <Invalid raw={props.raw} /> : <Body1 className={styles.muted}>{t("NoRecords")}</Body1>;
    if (props.records.length === 0) return <Body1 className={styles.muted}>{t("NoRecords")}</Body1>;
    return (
        <ul className={styles.list}>
            {props.records.map((r, i) => {
                const id = normalizeGuid(r.id);
                const text = r.label?.trim() ? r.label : (id ?? "");
                // Links are built from a checked table name and GUID only, never from stored URLs.
                const href = isLogicalName(r.table) && id ? `${props.clientUrl}/main.aspx?pagetype=entityrecord&etn=${r.table}&id=${id}` : null;
                return (
                    <li key={i} className={styles.row}>
                        <Badge appearance="outline" color={r.action === "linked" ? "informative" : "success"}>
                            {t(r.action === "linked" ? "Action_linked" : "Action_created")}
                        </Badge>
                        <TableName record={r} />
                        {href ? (
                            <Link href={href} target="_blank" rel="noopener noreferrer">
                                {text}
                            </Link>
                        ) : (
                            <Body1>{text}</Body1>
                        )}
                    </li>
                );
            })}
        </ul>
    );
}

/** The table's display name: stored with the record since 0.1.0.3; for older rows read from metadata; else the logical name. */
function TableName(props: { record: CreatedRecord }): React.ReactElement {
    const { api } = useServices();
    const styles = useStyles();
    const stored = props.record.tableLabel?.trim();
    const table = props.record.table;
    const metadata = useAsync(!stored && isLogicalName(table) ? () => api.getTableMetadata(table) : null, [api, stored, table]);
    return <Caption1 className={styles.muted}>{stored ?? metadata.value?.displayName ?? table}</Caption1>;
}

function TraceView(props: { trace: Trace | undefined; raw: string | null }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    if (!props.trace) return props.raw?.trim() ? <Invalid raw={props.raw} /> : <Body1 className={styles.muted}>{t("NoTrace")}</Body1>;
    return <TraceDetails trace={props.trace} />;
}
