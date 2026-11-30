import { Component, input } from '@angular/core';

@Component({
  selector: 'app-alert',
  template: `@if (message()) { <div class="alert" [class.alert-ok]="kind() === 'ok'" role="alert">{{ message() }}</div> }`,
})
export class Alert {
  readonly message = input<string | null>(null);
  readonly kind = input<'error' | 'ok'>('error');
}
