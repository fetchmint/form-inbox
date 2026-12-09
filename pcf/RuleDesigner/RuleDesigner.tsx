import * as React from "react";
import { Body1, Checkbox, Radio, RadioGroup, Spinner, Subtitle1, makeStyles, tokens } from "@fluentui/react-components";
import { TableMetadata, TestRuleResult } from "../shared/contracts";
import { isLookup } from "../shared/metadata";
import {
    AccountStep,
    ContactStep,
    Mapping,
    RuleDefinition,
    defaultAccount,
    defaultContact,
    parseDefinition,
    serializeDefinition,
} from "../shared/rule";
import { ErrorBar, Mark, useAsync, useDebounced, useServices } from "../shared/ui";
import { Conditions } from "./Conditions";
import { MappingList } from "./Mappings";
import { OwnerPicker } from "./OwnerPicker";
import { Choice, PickerOption, SearchPicker } from "./pickers";
import { MessageList, StepCard } from "./StepCard";
import { TestPanel } from "./TestPanel";
import { Messages, NO_MESSAGES, forCard, forTop } from "./messages";

export interface RuleDesignerProps {
    /** Stored fmint_definition. */
    value: string | null;
    webFormId: string | null;
    /** The rule record being edited (null for a new rule). */
    ruleId: string | null;
    disabled: boolean;
    onChange: (json: string) => void;
}

const useStyles = makeStyles({
    root: { display: "flex", flexDirection: "column", gap: "12px", width: "100%", paddingBottom: "8px" },
    status: { display: "flex", gap: "8px", alignItems: "center", minHeight: "24px" },
    then: { margin: "8px 0 0 0" },
    fields: { display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(240px, 1fr))", gap: "12px", alignItems: "end" },
    stack: { display: "flex", flexDirection: "column", gap: "8px" },
    muted: { color: tokens.colorNeutralForeground3 },
});

/** Mapping rows for the table's required columns, with lookups pointed at the contact or account. */
function requiredMappings(table: TableMetadata): Mapping[] {
    return table.columns
        .filter((c) => c.required)
        .map((c): Mapping => {
            if (!isLookup(c)) return { column: c.logicalName, field: "" };
            return { column: c.logicalName, lookup: c.targets?.includes("contact") || !c.targets?.includes("account") ? "contact" : "account" };
        });
}

function rowPaths(step: string, count: number): string[] {
    return Array.from({ length: count }, (_, i) => `${step}[${i}]`);
}

export function RuleDesigner(props: RuleDesignerProps): React.ReactElement {
    const { t, api } = useServices();
    const styles = useStyles();
    const { onChange, webFormId } = props;

    // The definition being edited, and the JSON we last wrote, so our own writes don't re-parse.
    const [parsed, setParsed] = React.useState(() => parseDefinition(props.value));
    const lastJson = React.useRef<string | null>(props.value);
    React.useEffect(() => {
        if (props.value !== lastJson.current) {
            lastJson.current = props.value;
            setParsed(parseDefinition(props.value));
        }
    }, [props.value]);
    const definition = parsed.ok ? parsed.definition : null;
    const definitionRef = React.useRef(definition);
    definitionRef.current = definition;
    // Settings of a step that was switched off, restored when it's switched on again.
    const stash = React.useRef<Partial<RuleDefinition>>({});

    const update = React.useCallback(
        (change: (d: RuleDefinition) => RuleDefinition) => {
            const current = definitionRef.current;
            if (!current) return;
            const next = change(current);
            if (next === current) return;
            definitionRef.current = next;
            const json = serializeDefinition(next);
            lastJson.current = json;
            setParsed({ ok: true, definition: next });
            onChange(json);
        },
        [onChange],
    );

    const json = definition ? serializeDefinition(definition) : "";
    const setup = useAsync(() => api.getSetupStatus(), [api]);
    const webForm = useAsync(webFormId ? () => api.getWebForm(webFormId) : null, [api, webFormId]);
    const contactTable = useAsync(definition?.contact ? () => api.getTableMetadata("contact") : null, [api, !!definition?.contact]);
    const mainTableName = definition?.main?.table ?? "";
    const mainTable = useAsync(mainTableName ? () => api.getTableMetadata(mainTableName) : null, [api, mainTableName]);

    // Validation: TestRule without a submission, a moment after the last edit.
    const debouncedJson = useDebounced(json, 700);
    const validation = useAsync<TestRuleResult | null>(debouncedJson ? () => api.testRule({ definition: debouncedJson, webFormId, ruleId: props.ruleId }) : null, [api, debouncedJson, webFormId, props.ruleId]);
    const messages: Messages = validation.value ? { errors: validation.value.errors, warnings: validation.value.warnings } : NO_MESSAGES;
    const checking = validation.loading || debouncedJson !== json;

    if (!parsed.ok || !definition) {
        return (
            <div className={styles.root}>
                <ErrorBar>{t("InvalidDefinition", parsed.ok ? "" : parsed.error)}</ErrorBar>
            </div>
        );
    }

    const disabled = props.disabled;
    const fields: PickerOption[] = (webForm.value?.knownFields ?? []).map((f) => ({ value: f, text: f }));
    const tables = setup.value?.allowedTables ?? [];
    const toggle = <K extends "contact" | "account" | "main" | "owner">(key: K, on: boolean, fallback: () => NonNullable<RuleDefinition[K]>) =>
        update((d) => {
            if (on) return { ...d, [key]: stash.current[key] ?? fallback() };
            stash.current[key] = d[key];
            return { ...d, [key]: null };
        });
    const setContact = (contact: ContactStep) => update((d) => ({ ...d, contact }));
    const setAccount = (account: AccountStep) => update((d) => ({ ...d, account }));

    const changeTable = (table: string) => {
        update((d) => ({ ...d, main: { ...(d.main ?? { mappings: [] }), table, mappings: [] } }));
        void (async () => {
            try {
                const metadata = await api.getTableMetadata(table);
                update((d) => (d.main?.table === table && d.main.mappings.length === 0 ? { ...d, main: { ...d.main, mappings: requiredMappings(metadata) } } : d));
            } catch {
                // The mapping list shows the metadata error.
            }
        })();
    };

    const errorCount = validation.value?.errors.length ?? 0;
    const warningCount = validation.value?.warnings.length ?? 0;

    return (
        <div className={styles.root}>
            <div className={styles.status} aria-live="polite">
                {checking ? (
                    <Spinner size="tiny" label={t("Checking")} />
                ) : validation.error ? (
                    <Body1>{t("CheckFailed", validation.error)}</Body1>
                ) : validation.value ? (
                    <>
                        <Mark state={errorCount ? "error" : warningCount ? "warn" : "ok"} label={t(errorCount ? "Error" : warningCount ? "Warning" : "Ok")} />
                        <Body1>{errorCount ? t("Status_Errors", errorCount, warningCount) : warningCount ? t("Status_Warnings", warningCount) : t("Status_Ok")}</Body1>
                    </>
                ) : null}
            </div>
            {api.isFake && <ErrorBar intent="info">{t("FakeData")}</ErrorBar>}
            {setup.error && <ErrorBar intent="warning">{t("SetupError", setup.error)}</ErrorBar>}
            {webForm.error && <ErrorBar intent="warning">{t("WebFormError", webForm.error)}</ErrorBar>}
            <MessageList messages={forTop(messages)} />

            <StepCard badge="?" title={t("When_Title")} description={t("When_Desc")} messages={forCard(messages, "when", rowPaths("when", definition.when.length))}>
                {definition.when.length === 0 && <Body1 className={styles.muted}>{t("When_Empty")}</Body1>}
                <Conditions
                    conditions={definition.when}
                    fields={fields}
                    disabled={disabled}
                    messages={messages}
                    onChange={(when) => update((d) => ({ ...d, when }))}
                />
            </StepCard>

            <Subtitle1 as="h2" className={styles.then}>
                {t("Then_Title")}
            </Subtitle1>

            <StepCard
                badge="1"
                title={t("Spam_Title")}
                description={t("Spam_Desc")}
                on={definition.spam === true}
                onToggle={(on) => update((d) => ({ ...d, spam: on }))}
                disabled={disabled}
                messages={forCard(messages, "spam", [])}
            >
                <ErrorBar intent="info">{t("Spam_On")}</ErrorBar>
            </StepCard>

            <StepCard
                badge="2"
                title={t("Contact_Title")}
                description={t("Contact_Desc")}
                on={!!definition.contact}
                onToggle={(on) => toggle("contact", on, defaultContact)}
                disabled={disabled}
                messages={forCard(messages, "contact", rowPaths("contact.mappings", definition.contact?.mappings.length ?? 0))}
            >
                {definition.contact && (
                    <ContactBody
                        contact={definition.contact}
                        fields={fields}
                        disabled={disabled}
                        table={contactTable.value}
                        tableLoading={contactTable.loading}
                        tableError={contactTable.error}
                        messages={messages}
                        onChange={setContact}
                    />
                )}
            </StepCard>

            <StepCard
                badge="3"
                title={t("Account_Title")}
                description={t("Account_Desc")}
                on={!!definition.account}
                onToggle={(on) => toggle("account", on, defaultAccount)}
                disabled={disabled}
                messages={forCard(messages, "account", [])}
            >
                {definition.account && <AccountBody account={definition.account} fields={fields} disabled={disabled} onChange={setAccount} />}
            </StepCard>

            <StepCard
                badge="4"
                title={t("Main_Title")}
                description={t("Main_Desc")}
                on={!!definition.main}
                onToggle={(on) => toggle("main", on, () => ({ table: "", mappings: [] }))}
                disabled={disabled}
                messages={forCard(messages, "main", rowPaths("main.mappings", definition.main?.mappings.length ?? 0))}
            >
                {definition.main && (
                    <div className={styles.stack}>
                        <div className={styles.fields}>
                            <Choice<string>
                                showLabel
                                label={t("Main_Table")}
                                placeholder={setup.loading ? t("Loading") : t("Main_TablePlaceholder")}
                                disabled={disabled || setup.loading}
                                value={definition.main.table}
                                options={[...tables]
                                    .sort((a, b) => a.label.localeCompare(b.label))
                                    .map((tb) => ({ value: tb.table, text: tb.label }))}
                                onChange={changeTable}
                            />
                        </div>
                        {definition.main.table && (
                            <MappingList
                                step="main"
                                mappings={definition.main.mappings}
                                table={mainTable.value}
                                loading={mainTable.loading}
                                error={mainTable.error}
                                allowLookups
                                fields={fields}
                                disabled={disabled}
                                messages={messages}
                                onChange={(mappings) => update((d) => (d.main ? { ...d, main: { ...d.main, mappings } } : d))}
                            />
                        )}
                    </div>
                )}
            </StepCard>

            <StepCard
                badge="5"
                title={t("Attachments_Title")}
                description={t("Attachments_Desc")}
                on={definition.attachments === true}
                onToggle={(on) => update((d) => ({ ...d, attachments: on }))}
                disabled={disabled}
                messages={forCard(messages, "attachments", [])}
            />

            <StepCard
                badge="6"
                title={t("Owner_Title")}
                description={t("Owner_Desc")}
                on={!!definition.owner}
                onToggle={(on) => toggle("owner", on, () => ({ type: "team", id: "", name: "" }))}
                disabled={disabled}
                messages={forCard(messages, "owner", [])}
            >
                {definition.owner && <OwnerPicker owner={definition.owner} disabled={disabled} onChange={(owner) => update((d) => ({ ...d, owner }))} />}
            </StepCard>

            <StepCard badge="7" title={t("Finish_Title")} description={t("Finish_Desc")} messages={forCard(messages, "finish", [])}>
                <RadioGroup
                    aria-label={t("Finish_Title")}
                    disabled={disabled}
                    value={definition.finish === "convert" ? "convert" : "review"}
                    onChange={(_, data) => update((d) => ({ ...d, finish: data.value === "convert" ? "convert" : "review" }))}
                >
                    <Radio value="convert" label={t("Finish_convert")} />
                    <Radio value="review" label={t("Finish_review")} />
                </RadioGroup>
            </StepCard>

            <TestPanel definition={json} webFormId={webFormId} ruleId={props.ruleId} />
        </div>
    );
}

function ContactBody(props: {
    contact: ContactStep;
    fields: PickerOption[];
    disabled: boolean;
    table: TableMetadata | undefined;
    tableLoading: boolean;
    tableError?: string;
    messages: Messages;
    onChange: (contact: ContactStep) => void;
}): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const { contact, disabled } = props;
    return (
        <div className={styles.stack}>
            <div className={styles.fields}>
                <SearchPicker
                    showLabel
                    freeform
                    label={t("Contact_EmailField")}
                    placeholder={t("FieldPlaceholder")}
                    disabled={disabled}
                    value={contact.emailField}
                    options={props.fields}
                    onChange={(emailField) => props.onChange({ ...contact, emailField })}
                />
                <Choice<ContactStep["alsoMatch"]>
                    showLabel
                    label={t("Contact_AlsoMatch")}
                    disabled={disabled}
                    value={contact.alsoMatch}
                    options={[
                        { value: "none", text: t("AlsoMatch_none") },
                        { value: "phone", text: t("AlsoMatch_phone") },
                        { value: "lastName", text: t("AlsoMatch_lastName") },
                    ]}
                    onChange={(alsoMatch) => props.onChange({ ...contact, alsoMatch })}
                />
                {contact.alsoMatch === "phone" && (
                    <SearchPicker
                        showLabel
                        freeform
                        label={t("Contact_PhoneField")}
                        placeholder={t("FieldPlaceholder")}
                        disabled={disabled}
                        value={contact.phoneField ?? ""}
                        options={props.fields}
                        onChange={(phoneField) => props.onChange({ ...contact, phoneField })}
                    />
                )}
            </div>
            <Body1 className={styles.muted}>{t("Contact_NewOnly")}</Body1>
            <MappingList
                step="contact"
                mappings={contact.mappings}
                table={props.table}
                loading={props.tableLoading}
                error={props.tableError}
                allowLookups={false}
                fields={props.fields}
                disabled={disabled}
                messages={props.messages}
                onChange={(mappings) => props.onChange({ ...contact, mappings })}
            />
        </div>
    );
}

function AccountBody(props: { account: AccountStep; fields: PickerOption[]; disabled: boolean; onChange: (account: AccountStep) => void }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const { account, disabled } = props;
    return (
        <div className={styles.stack}>
            <Checkbox
                disabled={disabled}
                checked={account.useContactParent}
                label={t("Account_UseParent")}
                onChange={(_, data) => props.onChange({ ...account, useContactParent: data.checked === true })}
            />
            <div className={styles.fields}>
                <SearchPicker
                    showLabel
                    freeform
                    label={t("Account_NameField")}
                    placeholder={t("FieldPlaceholder")}
                    disabled={disabled}
                    value={account.nameField ?? ""}
                    options={props.fields}
                    onChange={(nameField) => props.onChange({ ...account, nameField })}
                />
            </div>
            <Checkbox
                disabled={disabled}
                checked={account.create}
                label={t("Account_Create")}
                onChange={(_, data) => props.onChange({ ...account, create: data.checked === true })}
            />
        </div>
    );
}
