import { useState } from "react";
import {
  Button,
  Checkbox,
  Dialog,
  Fieldset,
  Heading,
  Paragraph,
  Radio,
  Spinner,
} from "@digdir/designsystemet-react";
import { Estate } from "../../interfaces/IEstate";
import "./style.css";

interface IProps {
  estate: Estate;
  open: boolean;
  loading: boolean;
  onClose: () => void;
  onSubmit: (
    heirsAcceptingDebt: string[],
    originalProbateRecipient: string,
  ) => void;
}

interface PersonHeir {
  nin: string;
  name: string;
  powerOfAttorney: boolean;
}

const getPersonHeirs = (estate: Estate): PersonHeir[] =>
  estate.heirs
    .filter((heir) => heir.type === "Person" && heir.ssn)
    .map((heir) => ({
      nin: heir.ssn,
      name:
        estate.metadata?.persons?.find((p) => p.nin === heir.ssn)?.name ||
        "<ukjent>",
      powerOfAttorney: heir.powerOfAttorney === true,
    }));

export default function IssuePrivateProbateDialog({
  estate,
  open,
  loading,
  onClose,
  onSubmit,
}: IProps) {
  const personHeirs = getPersonHeirs(estate);
  const hasOtherHeirs = estate.heirs.length > personHeirs.length;

  const [selected, setSelected] = useState<string[]>([]);
  const [recipient, setRecipient] = useState<string | null>(null);
  const [wasOpen, setWasOpen] = useState(false);

  // Reset to the default selection every time the dialog opens
  if (open !== wasOpen) {
    setWasOpen(open);
    if (open) {
      const defaults = personHeirs
        .filter((h) => h.powerOfAttorney)
        .map((h) => h.nin);
      setSelected(defaults);
      setRecipient(defaults[0] ?? null);
    }
  }

  // Keep heirs in the order they appear in the estate
  const checkedHeirs = personHeirs.filter((h) => selected.includes(h.nin));

  const toggleHeir = (nin: string, checked: boolean) => {
    const next = checked
      ? [...selected, nin]
      : selected.filter((n) => n !== nin);
    setSelected(next);

    if (!checked && recipient === nin) {
      // Move the recipient to the next checked heir, or the first one if none follows
      const ordered = personHeirs.filter((h) => next.includes(h.nin));
      const index = personHeirs.findIndex((h) => h.nin === nin);
      const following = ordered.find(
        (h) => personHeirs.findIndex((p) => p.nin === h.nin) > index,
      );
      setRecipient((following ?? ordered[0])?.nin ?? null);
    } else if (checked && recipient === null) {
      setRecipient(nin);
    }
  };

  const canSubmit = checkedHeirs.length > 0 && recipient !== null && !loading;

  return (
    <Dialog
      open={open}
      onClose={onClose}
      closedby="any"
      className="issue-private-probate-dialog"
    >
      <Dialog.Block>
        <Heading level={2} data-size="sm">
          Utsted skifteattest - privat skifte
        </Heading>
      </Dialog.Block>
      <Dialog.Block>
        <Paragraph data-size="sm">
          Denne funksjonen er KUN ment å simulere utsendelse av skifteattest
          fra DA uten at det på forhånd er sendt inn en skifteerklæring via
          Digitalt Dødsbo.
        </Paragraph>
        <Paragraph data-size="sm">
          Dersom man heller ønsker en skifteattest som tar hensyn til valg tatt
          i skifteerklæringen skal dette gjøres ved å sende inn
          skifteerklæringen.
        </Paragraph>

        {personHeirs.length === 0 ? (
          <Paragraph>
            Boet har ingen arvinger med fødselsnummer, og det kan derfor ikke
            utstedes en skifteattest for privat skifte.
          </Paragraph>
        ) : (
          <>
            <Fieldset>
              <Fieldset.Legend>
                Arvinger som påtar seg gjeldsansvar
              </Fieldset.Legend>
              <Fieldset.Description>
                Minst én arving må påta seg gjeldsansvar.
                {hasOtherHeirs &&
                  " Arvinger uten fødselsnummer og foretak påtar seg aldri gjeldsansvar."}
              </Fieldset.Description>
              {personHeirs.map((heir) => (
                <Checkbox
                  key={heir.nin}
                  label={heir.name}
                  description={heir.nin}
                  value={heir.nin}
                  checked={selected.includes(heir.nin)}
                  disabled={loading}
                  onChange={(e) => toggleHeir(heir.nin, e.target.checked)}
                />
              ))}
            </Fieldset>

            <Fieldset>
              <Fieldset.Legend>Mottaker av original skifteattest</Fieldset.Legend>
              {checkedHeirs.length === 0 ? (
                <Fieldset.Description>
                  Velg minst én arving som påtar seg gjeldsansvar.
                </Fieldset.Description>
              ) : (
                checkedHeirs.map((heir) => (
                  <Radio
                    key={heir.nin}
                    name={`original-probate-recipient-${estate.estateSsn}`}
                    label={heir.name}
                    description={heir.nin}
                    value={heir.nin}
                    checked={recipient === heir.nin}
                    disabled={loading}
                    onChange={() => setRecipient(heir.nin)}
                  />
                ))
              )}
            </Fieldset>
          </>
        )}
      </Dialog.Block>
      <Dialog.Block>
        <div className="issue-private-probate-dialog__buttons">
          <Button
            disabled={!canSubmit}
            onClick={() =>
              recipient &&
              onSubmit(
                checkedHeirs.map((h) => h.nin),
                recipient,
              )
            }
          >
            {loading && <Spinner aria-label="laster" data-size="sm" />}
            Utsted skifteattest
          </Button>
          <Button variant="secondary" onClick={onClose} disabled={loading}>
            Avbryt
          </Button>
        </div>
      </Dialog.Block>
    </Dialog>
  );
}
