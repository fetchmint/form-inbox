import * as React from "react";
import {
    Body1,
    Button,
    Link,
    Spinner,
    Table,
    TableBody,
    TableCell,
    TableHeader,
    TableHeaderCell,
    TableRow,
    Title3,
    makeStyles,
    tokens,
} from "@fluentui/react-components";
import { AllowedTable, SetupStatus } from "../shared/contracts";
import { CheckState, ErrorBar, Mark, Section, errorText, formatDateTime, useServices } from "../shared/ui";

const DOCS = "https://github.com/fetchmint/form-inbox/blob/main/docs/";
const DOC_LINKS = [
    ["Doc_Setup", "setup.md"],
    ["Doc_Rules", "rules.md"],
    ["Doc_Security", "security.md"],
    ["Doc_Privacy", "privacy.md"],
] as const;
// What every allowed table needs (docs/setup.md step 4). Append is only needed for some rules (lookups, a new
// contact's company), so it's shown for information; the rule designer checks it per rule. Write is never needed.
const FLAGS = [
    ["create", "Col_Create", true],
    ["read", "Col_Read", true],
    ["append", "Col_Append", false],
    ["appendTo", "Col_AppendTo", true],
] as const;

const useStyles = makeStyles({
    root: { height: "100%", overflowY: "auto", padding: "24px", boxSizing: "border-box", backgroundColor: tokens.colorNeutralBackground2 },
    header: { display: "flex", alignItems: "flex-start", justifyContent: "space-between", gap: "16px", marginBottom: "16px", flexWrap: "wrap" },
    grid: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(360px, 1fr))", gap: "16px", alignItems: "start" },
    heading: { display: "flex", flexDirection: "column", gap: "4px", "& h1": { margin: 0 } },
    wide: { gridColumn: "1 / -1" },
    list: { listStyleType: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: "8px" },
    item: { display: "flex", gap: "8px", alignItems: "baseline" },
    flag: { textAlign: "center" },
});

/** Strips trailing ".0" parts so "0.1.0.0" and "0.1.0" compare equal. */
function normalizeVersion(version: string): string {
    return version.trim().replace(/(\.0)+$/, "");
}

function missingFlags(table: AllowedTable): string[] {
    return FLAGS.filter(([flag, , required]) => required && !table[flag]).map(([, key]) => key);
}

export function SetupPage(props: { title: string | null; designer?: boolean }): React.ReactElement {
    const { t, api } = useServices();
    const styles = useStyles();
    const [status, setStatus] = React.useState<SetupStatus | null>(null);
    const [error, setError] = React.useState<string | null>(null);
    const [loading, setLoading] = React.useState(true);

    const load = React.useCallback(() => {
        if (props.designer) {
            setLoading(false);
            return;
        }
        void (async () => {
            setLoading(true);
            setError(null);
            try {
                setStatus(await api.getSetupStatus());
            } catch (e) {
                setError(errorText(e));
            } finally {
                setLoading(false);
            }
        })();
    }, [api, props.designer]);
    React.useEffect(load, [load]);

    const item = (state: CheckState, text: string, key: string) => (
        <li className={styles.item} key={key}>
            <Mark state={state} label={t(`State_${state}`)} />
            <Body1>{text}</Body1>
        </li>
    );

    return (
        <main className={styles.root} aria-busy={loading}>
            <div className={styles.header}>
                <div className={styles.heading}>
                    <Title3 as="h1">{props.title?.trim() ? props.title : t("Title_Default")}</Title3>
                    <Body1>{t("Intro")}</Body1>
                </div>
                <Button onClick={load} disabled={loading}>
                    {t("Refresh")}
                </Button>
            </div>
            {api.isFake && <ErrorBar intent="info">{t("FakeData")}</ErrorBar>}
            {props.designer && <ErrorBar intent="info">{t("DesignerPreview")}</ErrorBar>}
            {error && <ErrorBar>{t("LoadError", error)}</ErrorBar>}
            {loading && !status && <Spinner label={t("Loading")} />}
            {status && (
                <div className={styles.grid} style={{ marginTop: 16 }}>
                    <Section title={t("Section_AppUser")}>
                        <ul className={styles.list}>
                            {status.applicationUsers.length === 0 && item("error", t("AppUser_None"), "none")}
                            {status.applicationUsers.map((u) =>
                                !u.hasServiceRole
                                    ? item("error", t("AppUser_MissingService", u.name), u.id)
                                    : !u.hasAllowedTablesRole
                                      ? item("error", t("AppUser_MissingAllowed", u.name), u.id)
                                      : item("ok", t("AppUser_Ok", u.name), u.id),
                            )}
                        </ul>
                    </Section>
                    <Section title={t("Section_Versions")}>
                        <ul className={styles.list}>
                            {!status.relayVersion
                                ? item("warn", t("Versions_NoRelay", status.solutionVersion ?? "?"), "v")
                                : normalizeVersion(status.relayVersion) === normalizeVersion(status.solutionVersion ?? "")
                                  ? item("ok", t("Versions_Match", status.solutionVersion ?? "?", status.relayVersion), "v")
                                  : item("warn", t("Versions_Differ", status.solutionVersion ?? "?", status.relayVersion), "v")}
                        </ul>
                    </Section>
                    <Section title={t("Section_Activity")}>
                        <ul className={styles.list}>
                            {status.lastSubmissionOn
                                ? item("ok", t("Last_Received", formatDateTime(status.lastSubmissionOn)), "last")
                                : item("warn", t("Last_None"), "last")}
                            {status.receivingOver15Min > 0
                                ? item("error", t("Receiving_Bad", status.receivingOver15Min), "recv")
                                : item("ok", t("Receiving_Ok"), "recv")}
                            {status.failed > 0 ? item("error", t("Failed_Bad", status.failed), "failed") : item("ok", t("Failed_Ok"), "failed")}
                        </ul>
                    </Section>
                    <Section title={t("Section_Tables")} className={styles.wide}>
                        <TablesSection tables={status.allowedTables} />
                    </Section>
                    {(status.checks ?? []).some((c) => c.id !== "appUser") && (
                        <Section title={t("Section_Checks")}>
                            <ul className={styles.list}>
                                {(status.checks ?? []).filter((c) => c.id !== "appUser").map((c) => item(c.ok ? "ok" : "error", c.text, c.id))}
                            </ul>
                        </Section>
                    )}
                    <Section title={t("Section_Docs")}>
                        <ul className={styles.list}>
                            {DOC_LINKS.map(([key, file]) => (
                                <li key={file}>
                                    <Link href={DOCS + file} target="_blank" rel="noopener noreferrer" aria-label={`${t(key)} ${t("OpensNewTab")}`}>
                                        {t(key)}
                                    </Link>
                                </li>
                            ))}
                        </ul>
                    </Section>
                </div>
            )}
        </main>
    );
}

function TablesSection(props: { tables: AllowedTable[] }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    if (props.tables.length === 0) {
        return (
            <ul className={styles.list}>
                <li className={styles.item}>
                    <Mark state="error" label={t("State_error")} />
                    <Body1>{t("Tables_None")}</Body1>
                </li>
            </ul>
        );
    }
    const incomplete = props.tables.filter((table) => missingFlags(table).length > 0).length;
    return (
        <>
            <div className={styles.item}>
                <Mark state={incomplete ? "error" : "ok"} label={t(incomplete ? "State_error" : "State_ok")} />
                <Body1>{incomplete ? t("Tables_Missing", incomplete, props.tables.length) : t("Tables_Ok", props.tables.length)}</Body1>
            </div>
            <Table size="small" aria-label={t("Tables_Caption")}>
                <TableHeader>
                    <TableRow>
                        <TableHeaderCell>{t("Col_Table")}</TableHeaderCell>
                        {FLAGS.map(([flag, key]) => (
                            <TableHeaderCell key={flag} className={styles.flag}>
                                {t(key)}
                            </TableHeaderCell>
                        ))}
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {props.tables.map((table) => (
                        <TableRow key={table.table}>
                            <TableCell>
                                {table.label} <span style={{ color: tokens.colorNeutralForeground3 }}>({table.table})</span>
                            </TableCell>
                            {FLAGS.map(([flag, , required]) => (
                                <TableCell key={flag} className={styles.flag}>
                                    <Mark state={table[flag] ? "ok" : required ? "error" : "info"} label={t(table[flag] ? "Has" : "HasNot")} />
                                </TableCell>
                            ))}
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
        </>
    );
}
