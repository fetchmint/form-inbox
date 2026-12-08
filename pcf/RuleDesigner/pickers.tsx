import * as React from "react";
import { Combobox, Dropdown, Field, Input, Option, makeStyles, tokens } from "@fluentui/react-components";

export interface PickerOption {
    value: string;
    text: string;
    hint?: string;
}

interface CommonProps {
    /** Accessible name; shown above the control when `showLabel` is set. */
    label: string;
    showLabel?: boolean;
    disabled?: boolean;
    className?: string;
}

const usePickerStyles = makeStyles({
    hint: { color: tokens.colorNeutralForeground3, marginLeft: "6px", fontSize: tokens.fontSizeBase200 },
    control: { minWidth: "160px", width: "100%" },
});

/** Wraps a control in a Field with a visible label, or gives it an aria-label. */
function Labeled(props: CommonProps & { children: React.ReactElement<{ "aria-label"?: string }> }): React.ReactElement {
    if (props.showLabel) {
        return (
            <Field label={props.label} className={props.className}>
                {props.children}
            </Field>
        );
    }
    return <div className={props.className}>{React.cloneElement(props.children, { "aria-label": props.label })}</div>;
}

/**
 * Combobox that filters as you type. With `freeform` any text is accepted (field names that no
 * submission has sent yet); without it the value must be one of the options (columns).
 */
export function SearchPicker(
    props: CommonProps & { value: string; options: PickerOption[]; onChange: (value: string) => void; freeform?: boolean; placeholder?: string },
): React.ReactElement {
    const styles = usePickerStyles();
    const selected = props.options.find((o) => o.value === props.value);
    const display = selected?.text ?? props.value;
    const [text, setText] = React.useState(display);
    const [typing, setTyping] = React.useState(false);
    React.useEffect(() => {
        if (!typing) setText(display);
    }, [display, typing]);

    const query = text.trim().toLowerCase();
    const visible = typing && query ? props.options.filter((o) => o.text.toLowerCase().includes(query) || o.value.toLowerCase().includes(query)) : props.options;

    const commit = () => {
        setTyping(false);
        if (props.freeform) {
            if (text.trim() !== props.value) props.onChange(text.trim());
        } else {
            setText(display);
        }
    };

    return (
        <Labeled label={props.label} showLabel={props.showLabel} className={props.className}>
            <Combobox
                className={styles.control}
                freeform={props.freeform}
                disabled={props.disabled}
                placeholder={props.placeholder}
                value={text}
                selectedOptions={selected ? [selected.value] : []}
                onChange={(e) => {
                    setTyping(true);
                    setText(e.target.value);
                }}
                onOptionSelect={(_, data) => {
                    setTyping(false);
                    if (data.optionValue === undefined) return;
                    const option = props.options.find((o) => o.value === data.optionValue);
                    setText(option?.text ?? data.optionValue);
                    if (data.optionValue !== props.value) props.onChange(data.optionValue);
                }}
                onBlur={commit}
            >
                {visible.map((o) => (
                    <Option key={o.value} value={o.value} text={o.text}>
                        {o.text}
                        {o.hint && <span className={styles.hint}>{o.hint}</span>}
                    </Option>
                ))}
            </Combobox>
        </Labeled>
    );
}

/** Dropdown for a short fixed list. */
export function Choice<T extends string>(
    props: CommonProps & { value: T | ""; options: { value: T; text: string }[]; onChange: (value: T) => void; placeholder?: string },
): React.ReactElement {
    const styles = usePickerStyles();
    const selected = props.options.find((o) => o.value === props.value);
    return (
        <Labeled label={props.label} showLabel={props.showLabel} className={props.className}>
            <Dropdown
                className={styles.control}
                disabled={props.disabled}
                placeholder={props.placeholder}
                value={selected?.text ?? ""}
                selectedOptions={selected ? [selected.value] : []}
                onOptionSelect={(_, data) => {
                    const option = props.options.find((o) => o.value === data.optionValue);
                    if (option && option.value !== props.value) props.onChange(option.value);
                }}
            >
                {props.options.map((o) => (
                    <Option key={o.value} value={o.value}>
                        {o.text}
                    </Option>
                ))}
            </Dropdown>
        </Labeled>
    );
}

/** Plain text input. */
export function TextBox(props: CommonProps & { value: string; onChange: (value: string) => void; placeholder?: string }): React.ReactElement {
    const styles = usePickerStyles();
    return (
        <Labeled label={props.label} showLabel={props.showLabel} className={props.className}>
            <Input
                className={styles.control}
                disabled={props.disabled}
                placeholder={props.placeholder}
                value={props.value}
                onChange={(_, data) => props.onChange(data.value)}
            />
        </Labeled>
    );
}

/** Comma-separated list ("single, double") that keeps what the user types until it parses to something new. */
export function ListInput(props: CommonProps & { values: string[]; onChange: (values: string[]) => void; placeholder?: string }): React.ReactElement {
    const parse = (s: string) =>
        s
            .split(",")
            .map((v) => v.trim())
            .filter((v) => v.length > 0);
    const joined = props.values.join(", ");
    const [text, setText] = React.useState(joined);
    React.useEffect(() => {
        if (parse(text).join(", ") !== joined) setText(joined);
        // Only react to changes from outside.
    }, [joined]);
    return (
        <TextBox
            label={props.label}
            showLabel={props.showLabel}
            disabled={props.disabled}
            className={props.className}
            placeholder={props.placeholder}
            value={text}
            onChange={(value) => {
                setText(value);
                props.onChange(parse(value));
            }}
        />
    );
}
