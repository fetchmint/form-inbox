import * as React from "react";
import { Button, Caption1, Checkbox, Spinner, makeStyles, tokens } from "@fluentui/react-components";
import { ColumnMetadata, TableMetadata } from "../shared/contracts";
import { isLookup } from "../shared/metadata";
import { Mapping, MappingSource, mappingSource, withSource } from "../shared/rule";
import { ErrorBar, useServices } from "../shared/ui";
import { Choice, PickerOption, SearchPicker, TextBox } from "./pickers";
import { MessageList } from "./StepCard";
import { Messages, forRow } from "./messages";

const useStyles = makeStyles({
    list: { display: "flex", flexDirection: "column", gap: "12px" },
    grid: { display: "grid", gridTemplateColumns: "minmax(180px, 1.2fr) minmax(170px, 1fr) minmax(180px, 1.2fr) auto", gap: "8px", alignItems: "start" },
    head: { color: tokens.colorNeutralForeground3 },
    full: { gridColumn: "1 / -1" },
    extra: { gridColumn: "2 / -1", display: "flex", flexDirection: "column", gap: "6px" },
    choiceRow: { display: "grid", gridTemplateColumns: "minmax(140px, 1fr) auto minmax(160px, 1fr) auto", gap: "8px", alignItems: "center" },
    muted: { color: tokens.colorNeutralForeground3, paddingTop: "6px" },
});

/** Sources a lookup column can use: the contact and/or account from the earlier steps. */
function lookupSources(column: ColumnMetadata): MappingSource[] {
    return (["contact", "account"] as const).filter((s) => column.targets?.includes(s));
}

export function MappingList(props: {
    /** Path prefix for validation messages: "contact" or "main". */
    step: "contact" | "main";
    mappings: Mapping[];
    table: TableMetadata | undefined;
    loading: boolean;
    error?: string;
    allowLookups: boolean;
    fields: PickerOption[];
    disabled: boolean;
    messages: Messages;
    onChange: (mappings: Mapping[]) => void;
}): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    if (props.error) return <ErrorBar>{t("MetadataError", props.error)}</ErrorBar>;
    if (props.loading && !props.table) return <Spinner size="tiny" label={t("LoadingColumns")} />;
    const columns = (props.table?.columns ?? []).filter((c) => props.allowLookups || !isLookup(c));
    const set = (index: number, mapping: Mapping) => props.onChange(props.mappings.map((m, i) => (i === index ? mapping : m)));

    return (
        <div className={styles.list}>
            {props.mappings.length > 0 && (
                <div className={styles.grid} aria-hidden="true">
                    <Caption1 className={styles.head}>{t("Mapping_Column")}</Caption1>
                    <Caption1 className={styles.head}>{t("Mapping_Source")}</Caption1>
                    <Caption1 className={styles.head}>{t("Mapping_Value")}</Caption1>
                    <span />
                </div>
            )}
            {props.mappings.map((mapping, index) => (
                <MappingRow
                    key={index}
                    n={index + 1}
                    mapping={mapping}
                    columns={columns}
                    usedColumns={props.mappings.filter((_, i) => i !== index).map((m) => m.column)}
                    fields={props.fields}
                    disabled={props.disabled}
                    messages={forRow(props.messages, `${props.step}.mappings[${index}]`)}
                    onChange={(m) => set(index, m)}
                    onRemove={() => props.onChange(props.mappings.filter((_, i) => i !== index))}
                />
            ))}
            <div>
                <Button disabled={props.disabled || !props.table} onClick={() => props.onChange([...props.mappings, { column: "", field: "" }])}>
                    {t("Mapping_Add")}
                </Button>
            </div>
        </div>
    );
}

function MappingRow(props: {
    n: number;
    mapping: Mapping;
    columns: ColumnMetadata[];
    usedColumns: string[];
    fields: PickerOption[];
    disabled: boolean;
    messages: Messages;
    onChange: (mapping: Mapping) => void;
    onRemove: () => void;
}): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const { mapping, n, disabled } = props;
    const column = props.columns.find((c) => c.logicalName === mapping.column);
    const source = mappingSource(mapping);
    const columnOptions: PickerOption[] = props.columns
        .filter((c) => c.logicalName === mapping.column || !props.usedColumns.includes(c.logicalName))
        .map((c) => ({ value: c.logicalName, text: c.required ? `${c.displayName} *` : c.displayName, hint: `${c.logicalName} · ${t(`Type_${c.type}`)}` }));
    const sources: MappingSource[] = column && isLookup(column) ? lookupSources(column) : ["field", "constant"];

    const changeColumn = (logicalName: string) => {
        const next = props.columns.find((c) => c.logicalName === logicalName);
        let m: Mapping = { ...mapping, column: logicalName };
        if (next && isLookup(next)) {
            const allowed = lookupSources(next);
            if (!allowed.includes(source)) m = withSource(m, allowed[0] ?? "contact");
        } else if (source === "contact" || source === "account") {
            m = withSource(m, "field");
        } else if (source === "constant") {
            m = { ...m, constant: "" };
        }
        if (next?.type !== "Picklist") delete m.choices;
        if (next?.type !== "Boolean") delete m.invert;
        props.onChange(m);
    };

    return (
        <div className={styles.grid}>
            <SearchPicker
                label={t("Mapping_ColumnN", n)}
                placeholder={t("ColumnPlaceholder")}
                disabled={disabled}
                value={mapping.column}
                options={columnOptions}
                onChange={changeColumn}
            />
            {sources.length > 0 ? (
                <Choice<MappingSource>
                    label={t("Mapping_SourceN", n)}
                    disabled={disabled}
                    value={source}
                    options={sources.map((s) => ({ value: s, text: t(`Source_${s}`) }))}
                    onChange={(s) => props.onChange(withSource(mapping, s))}
                />
            ) : (
                <Caption1 className={styles.muted}>{t("Lookup_NotSupported")}</Caption1>
            )}
            <MappingValue mapping={mapping} column={column} n={n} fields={props.fields} disabled={disabled} onChange={props.onChange} />
            <Button appearance="subtle" disabled={disabled} aria-label={t("Mapping_Remove", n, column?.displayName ?? mapping.column)} onClick={props.onRemove}>
                {t("Remove")}
            </Button>
            {source === "field" && column?.type === "Picklist" && (
                <div className={styles.extra}>
                    <ChoiceMap n={n} column={column} choices={mapping.choices} disabled={disabled} onChange={(choices) => props.onChange({ ...mapping, choices })} />
                </div>
            )}
            {source === "field" && column?.type === "Boolean" && (
                <div className={styles.extra}>
                    <Checkbox
                        disabled={disabled}
                        checked={mapping.invert === true}
                        label={t("Mapping_Invert", column.displayName)}
                        onChange={(_, data) => {
                            const { invert: _invert, ...rest } = mapping;
                            props.onChange(data.checked === true ? { ...rest, invert: true } : rest);
                        }}
                    />
                </div>
            )}
            <div className={styles.full}>
                <MessageList messages={props.messages} />
            </div>
        </div>
    );
}

function MappingValue(props: { mapping: Mapping; column: ColumnMetadata | undefined; n: number; fields: PickerOption[]; disabled: boolean; onChange: (m: Mapping) => void }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const { mapping, column, n, disabled } = props;
    const source = mappingSource(mapping);
    if (source === "contact" || source === "account") return <Caption1 className={styles.muted}>{t(`SourceHint_${source}`)}</Caption1>;
    if (source === "field") {
        return (
            <SearchPicker
                freeform
                label={t("Mapping_FieldN", n)}
                placeholder={t("FieldPlaceholder")}
                disabled={disabled}
                value={mapping.field ?? ""}
                options={props.fields}
                onChange={(field) => props.onChange({ ...mapping, field })}
            />
        );
    }
    if (column?.type === "Picklist" || column?.type === "Boolean") {
        // Choice constants are stored as the option value; Yes/No constants as "true" / "false".
        const options = (column.options ?? []).map((o) => ({
            value: column.type === "Boolean" ? (o.value === 1 ? "true" : "false") : String(o.value),
            text: o.label,
        }));
        return (
            <Choice<string>
                label={t("Mapping_ConstantN", n)}
                disabled={disabled}
                value={mapping.constant ?? ""}
                options={options}
                onChange={(constant) => props.onChange({ ...mapping, constant })}
            />
        );
    }
    return (
        <TextBox
            label={t("Mapping_ConstantN", n)}
            placeholder={column?.type === "DateTime" ? t("DatePlaceholder") : t("ConstantPlaceholder")}
            disabled={disabled}
            value={mapping.constant ?? ""}
            onChange={(constant) => props.onChange({ ...mapping, constant })}
        />
    );
}

interface ChoiceEntry {
    key: string;
    value: number | null;
}

/** "Submitted value → choice" pairs for a Choice column. */
function ChoiceMap(props: {
    n: number;
    column: ColumnMetadata;
    choices: Record<string, number> | undefined;
    disabled: boolean;
    onChange: (choices: Record<string, number>) => void;
}): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const toEntries = (c: Record<string, number> | undefined): ChoiceEntry[] => Object.entries(c ?? {}).map(([key, value]) => ({ key, value }));
    const [entries, setEntries] = React.useState<ChoiceEntry[]>(() => toEntries(props.choices));
    const emitted = React.useRef(JSON.stringify(props.choices ?? {}));
    React.useEffect(() => {
        const incoming = JSON.stringify(props.choices ?? {});
        if (incoming !== emitted.current) {
            emitted.current = incoming;
            setEntries(toEntries(props.choices));
        }
    }, [props.choices]);

    const emit = (next: ChoiceEntry[]) => {
        setEntries(next);
        const choices: Record<string, number> = {};
        for (const e of next) if (e.key.trim() && e.value !== null) choices[e.key.trim()] = e.value;
        emitted.current = JSON.stringify(choices);
        props.onChange(choices);
    };
    const options = (props.column.options ?? []).map((o) => ({ value: String(o.value), text: o.label }));

    return (
        <>
            <Caption1>{t("ChoiceMap_Title", props.column.displayName)}</Caption1>
            {entries.map((entry, i) => (
                <div key={i} className={styles.choiceRow}>
                    <TextBox
                        label={t("ChoiceMap_Submitted", i + 1, props.n)}
                        placeholder={t("ChoiceMap_SubmittedPlaceholder")}
                        disabled={props.disabled}
                        value={entry.key}
                        onChange={(key) => emit(entries.map((e, j) => (j === i ? { ...e, key } : e)))}
                    />
                    <span aria-hidden="true">→</span>
                    <Choice<string>
                        label={t("ChoiceMap_Choice", i + 1, props.n)}
                        disabled={props.disabled}
                        value={entry.value === null ? "" : String(entry.value)}
                        options={options}
                        onChange={(v) => emit(entries.map((e, j) => (j === i ? { ...e, value: Number(v) } : e)))}
                    />
                    <Button appearance="subtle" disabled={props.disabled} aria-label={t("ChoiceMap_Remove", i + 1, props.n)} onClick={() => emit(entries.filter((_, j) => j !== i))}>
                        {t("Remove")}
                    </Button>
                </div>
            ))}
            <div>
                <Button size="small" disabled={props.disabled} onClick={() => setEntries([...entries, { key: "", value: null }])}>
                    {t("ChoiceMap_Add")}
                </Button>
            </div>
        </>
    );
}
