import {
  ApiError,
  saveSchedule,
  scheduleDraft,
  type ScheduleContent,
  type ScheduleDraft
} from '#lib/api.ts';
import { errorMessage } from '#lib/i18n/index.ts';

const MAX_UNDO = 50;

/**
 * Brouillon en cours d'édition. Chaque changement s'affiche aussitôt puis part au serveur, un envoi à la fois :
 * c'est lui qui trouve trous et chevauchements.
 */
export class ScheduleEditor {
  draft = $state.raw<ScheduleDraft>()!;
  content = $state.raw<ScheduleContent>()!;
  saving = $state(false);
  error = $state('');
  #past = $state.raw<ScheduleContent[]>([]);
  #pending = false;

  constructor(draft: ScheduleDraft) {
    this.#load(draft);
  }

  get canUndo() {
    return this.#past.length > 0;
  }

  change = (next: Partial<ScheduleContent>) => {
    this.#past = [...this.#past, this.content].slice(-MAX_UNDO);
    this.content = { ...this.content, ...next };
    void this.#save();
  };

  undo = () => {
    const previous = this.#past.at(-1);
    if (!previous) return;
    this.#past = this.#past.slice(0, -1);
    this.content = previous;
    void this.#save();
  };

  reload = async () => {
    try {
      this.#load(await scheduleDraft());
    } catch (cause) {
      this.#fail(cause);
    }
  };

  #load(draft: ScheduleDraft) {
    this.draft = draft;
    this.content = { slots: draft.slots, exceptions: draft.exceptions };
    this.#past = [];
    this.error = '';
  }

  async #save() {
    this.#pending = true;
    if (this.saving) return;
    this.saving = true;
    try {
      while (this.#pending) {
        this.#pending = false;
        this.draft = await saveSchedule(this.draft, this.content);
        this.error = '';
      }
    } catch (cause) {
      this.#pending = false;
      this.#fail(cause);
      // Refusé : on revient au dernier état accepté. Panne ou conflit : rien n'est perdu à l'écran.
      if (cause instanceof ApiError && cause.status === 400) {
        this.content = { slots: this.draft.slots, exceptions: this.draft.exceptions };
        this.#past = this.#past.slice(0, -1);
      }
    } finally {
      this.saving = false;
    }
  }

  #fail(cause: unknown) {
    this.error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
  }
}
