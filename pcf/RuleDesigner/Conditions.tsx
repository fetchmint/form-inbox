import * as React from "react";
import { Button, makeStyles } from "@fluentui/react-components";
import { useServices } from "../shared/ui";
import { Condition, FieldOp } from "../shared/rule";
import { Choice, ListInput, PickerOption, SearchPicker, TextBox } from "./pickers";
import { MessageList } from "./StepCard";
import { Messages, forRow } from "./messages";

const useStyles = makeStyles({
    list: { display: "flex", flexDirection: "column", gap: "12px" },
    row: { display: "grid", gridTemplateColumns: "150px minmax(160px, 1fr) 150px minmax(160px, 1fr) auto", gap: "8px", alignItems: "start" },
    wide: { gridColumn: "2 / 5" },
    messages: { gridColumn: "1 / -1" },
});

type ConditionType = Condition["type"];

export function Conditions(props: {
    conditions: Condition[];
    fields: PickerOption[];
    disabled: boolean;
    messages: Messages;
    onChange: (conditions: Condition[]) => void;
}): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const set = (index: number, condition: Condition) => props.onChange(props.conditions.map((c, i) => (i === index ? condition : c)));
    const remove = (index: number) => props.onChange(props.conditions.filter((_, i) => i !== index));

    return (
        <div className={styles.list}>
            {props.conditions.map((condition, index) => {
                const n = index + 1;
                return (
                    <div key={index} className={styles.row}>
                        <Choice<ConditionType>
                            label={t("Condition_Type", n)}
                            disabled={props.disabled}
                            value={condition.type}
                            options={[
                                { value: "field", text: t("Condition_field") },
                                { value: "source", text: t("Condition_source") },
                                { value: "contact", text: t("Condition_contact") },
                            ]}
                            onChange={(type) => set(index, newCondition(type))}
                        />
                        <ConditionDetails condition={condition} n={n} fields={props.fields} disabled={props.disabled} onChange={(c) => set(index, c)} />
                        <Button appearance="subtle" disabled={props.disabled} aria-label={t("Condition_Remove", n)} onClick={() => remove(index)}>
                            {t("Remove")}
                        </Button>
                        <div className={styles.messages}>
                            <MessageList messages={forRow(props.messages, `when[${index}]`)} />
                        </div>
                    </div>
                );
            })}
            <div>
                <Button disabled={props.disabled} onClick={() => props.onChange([...props.conditions, newCondition("field")])}>
                    {t("Condition_Add")}
                </Button>
            </div>
        </div>
    );
}

function newCondition(type: ConditionType): Condition {
    switch (type) {
        case "source":
            return { type, value: "direct" };
        case "contact":
            return { type, op: "exists" };
        default:
            return { type: "field", field: "", op: "notEmpty" };
    }
}

function ConditionDetails(props: { condition: Condition; n: number; fields: PickerOption[]; disabled: boolean; onChange: (c: Condition) => void }): React.ReactElement {
    const { t } = useServices();
    const styles = useStyles();
    const c = props.condition;
    if (c.type === "source") {
        return (
            <Choice<"direct" | "api">
                className={styles.wide}
                label={t("Condition_SourceValue", props.n)}
                disabled={props.disabled}
                value={c.value}
                options={[
                    { value: "direct", text: t("Source_direct") },
                    { value: "api", text: t("Source_api") },
                ]}
                onChange={(value) => props.onChange({ ...c, value })}
            />
        );
    }
    if (c.type === "contact") {
        return (
            <Choice<"exists" | "notExists">
                className={styles.wide}
                label={t("Condition_ContactOp", props.n)}
                disabled={props.disabled}
                value={c.op}
                options={[
                    { value: "exists", text: t("Contact_exists") },
                    { value: "notExists", text: t("Contact_notExists") },
                ]}
                onChange={(op) => props.onChange({ ...c, op })}
            />
        );
    }
    const ops: FieldOp[] = ["notEmpty", "empty", "equals", "contains", "isOneOf"];
    return (
        <>
            <SearchPicker
                freeform
                label={t("Condition_Field", props.n)}
                placeholder={t("FieldPlaceholder")}
                disabled={props.disabled}
                value={c.field}
                options={props.fields}
                onChange={(field) => props.onChange({ ...c, field })}
            />
            <Choice<FieldOp>
                label={t("Condition_Op", props.n)}
                disabled={props.disabled}
                value={c.op}
                options={ops.map((op) => ({ value: op, text: t(`Op_${op}`) }))}
                onChange={(op) => {
                    const { value: _value, values: _values, ...rest } = c;
                    props.onChange(
                        op === "equals" || op === "contains" ? { ...rest, op, value: c.value ?? "" } : op === "isOneOf" ? { ...rest, op, values: c.values ?? [] } : { ...rest, op },
                    );
                }}
            />
            {c.op === "equals" || c.op === "contains" ? (
                <TextBox label={t("Condition_Value", props.n)} disabled={props.disabled} value={c.value ?? ""} onChange={(value) => props.onChange({ ...c, value })} />
            ) : c.op === "isOneOf" ? (
                <ListInput
                    label={t("Condition_Values", props.n)}
                    placeholder={t("ValuesPlaceholder")}
                    disabled={props.disabled}
                    values={c.values ?? []}
                    onChange={(values) => props.onChange({ ...c, values })}
                />
            ) : (
                <span />
            )}
        </>
    );
}
