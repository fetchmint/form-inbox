import * as React from "react";
import { Combobox, Field, Option, Radio, RadioGroup, makeStyles } from "@fluentui/react-components";
import { OwnerStep } from "../shared/rule";
import { useAsync, useDebounced, useServices } from "../shared/ui";

const useStyles = makeStyles({
    root: { display: "grid", gridTemplateColumns: "auto minmax(220px, 360px)", gap: "16px", alignItems: "end" },
});

/** A fixed owner team or user, found by name. */
export function OwnerPicker(props: { owner: OwnerStep; disabled: boolean; onChange: (owner: OwnerStep) => void }): React.ReactElement {
    const { t, api } = useServices();
    const styles = useStyles();
    const { owner } = props;
    const [text, setText] = React.useState(owner.name);
    const [open, setOpen] = React.useState(false);
    React.useEffect(() => {
        if (!open) setText(owner.name);
    }, [owner.name, open]);
    const query = useDebounced(text, 300);
    const results = useAsync(open ? () => api.searchOwners(owner.type, query === owner.name ? "" : query) : null, [open, owner.type, query]);

    return (
        <div className={styles.root}>
            <Field label={t("Owner_Type")}>
                <RadioGroup
                    layout="horizontal"
                    disabled={props.disabled}
                    value={owner.type}
                    onChange={(_, data) => props.onChange({ ...owner, type: data.value === "user" ? "user" : "team", id: "", name: "" })}
                >
                    <Radio value="team" label={t("Owner_team")} />
                    <Radio value="user" label={t("Owner_user")} />
                </RadioGroup>
            </Field>
            <Field label={t(owner.type === "team" ? "Owner_SearchTeam" : "Owner_SearchUser")} validationMessage={results.error} validationState={results.error ? "error" : "none"}>
                <Combobox
                    disabled={props.disabled}
                    placeholder={t("Owner_Placeholder")}
                    value={text}
                    selectedOptions={owner.id ? [owner.id] : []}
                    onOpenChange={(_, data) => setOpen(data.open)}
                    onChange={(e) => {
                        setText(e.target.value);
                        setOpen(true);
                    }}
                    onOptionSelect={(_, data) => {
                        const found = results.value?.find((o) => o.id === data.optionValue);
                        if (found) {
                            setText(found.name);
                            props.onChange({ ...owner, type: found.type, id: found.id, name: found.name });
                        }
                    }}
                >
                    {results.loading && (
                        <Option disabled value="" text={t("Searching")}>
                            {t("Searching")}
                        </Option>
                    )}
                    {!results.loading && results.value?.length === 0 && (
                        <Option disabled value="" text={t("NoMatches")}>
                            {t("NoMatches")}
                        </Option>
                    )}
                    {(results.value ?? []).map((o) => (
                        <Option key={o.id} value={o.id} text={o.name}>
                            {o.name}
                        </Option>
                    ))}
                </Combobox>
            </Field>
        </div>
    );
}
