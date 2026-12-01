import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { VisitTrackerService } from './core/services/visit-tracker.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent {
  constructor() {
    // HEART (Adoption): una visita anónima por sesión del navegador.
    inject(VisitTrackerService).track();
  }
}
