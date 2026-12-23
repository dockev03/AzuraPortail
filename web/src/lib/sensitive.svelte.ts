import { ApiError, sendCode } from '#lib/api.ts';
import { errorMessage } from '#lib/i18n/index.ts';

/** Actions d'une page. Celle qui exige un code récent attend sa saisie puis repart (ADR-20). */
export class Actions {
  error = $state('');
  status = $state('');
  busy = $state(false);
  waiting = $state.raw<() => Promise<void>>();
  #done = '';

  run = async (action: () => Promise<void>, done = '') => {
    this.busy = true;
    this.error = '';
    this.status = '';
    try {
      await action();
      this.status = done;
    } catch (cause) {
      if (cause instanceof ApiError && cause.code === 'otp_code_required') {
        this.waiting = action;
        this.#done = done;
      } else this.error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      this.busy = false;
    }
  };

  resume = async (code: string) => {
    await sendCode(code);
    const action = this.waiting;
    this.waiting = undefined;
    if (action) await this.run(action, this.#done);
  };

  cancel = () => {
    this.waiting = undefined;
  };
}
