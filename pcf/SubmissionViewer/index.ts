import * as React from "react";
import { IInputs, IOutputs } from "./generated/ManifestTypes";
import { createDataverseApi, getClientUrl, getRecordId, isHarnessPlaceholder } from "../shared/dataverse";
import { FAKE_SUBMISSION } from "../shared/fakeApi";
import { Services, Shell, createStrings } from "../shared/ui";
import { SubmissionViewer as SubmissionViewerView, SubmissionViewerProps } from "./SubmissionViewer";

/** Read-only view of a submission: bound to fmint_payload, plus trace, outcome, created records and status. */
export class SubmissionViewer implements ComponentFramework.ReactControl<IInputs, IOutputs> {
    private services: Services;

    public init(context: ComponentFramework.Context<IInputs>): void {
        this.services = { t: createStrings(context.resources, "SubmissionViewer"), api: createDataverseApi(context) };
    }

    public updateView(context: ComponentFramework.Context<IInputs>): React.ReactElement {
        const p = context.parameters;
        let props: SubmissionViewerProps = {
            submissionId: getRecordId(context),
            payload: p.payload.raw,
            trace: p.trace?.raw ?? null,
            outcome: p.outcome?.raw ?? null,
            createdRecords: p.createdRecords?.raw ?? null,
            status: p.status?.raw ?? null,
            clientUrl: getClientUrl(context) ?? window.location.origin,
        };
        // In the local test harness an empty submission shows the kayak sample instead.
        if (this.services.api.isFake && (!props.payload || isHarnessPlaceholder(this.services.api, props.payload))) props = { ...props, ...FAKE_SUBMISSION, submissionId: FAKE_SUBMISSION.id };
        return React.createElement(Shell, { services: this.services }, React.createElement(SubmissionViewerView, props));
    }

    public getOutputs(): IOutputs {
        return {};
    }

    public destroy(): void {
        // Nothing to clean up.
    }
}
