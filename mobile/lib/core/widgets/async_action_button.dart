import 'package:flutter/material.dart';

/// Filled/tonal action button that can show a spinner plus an inline 取消
/// affordance while its own action is running.
///
/// Keeping the busy state per button is what stops one slow action from
/// disabling a whole action bar.
class AsyncActionButton extends StatelessWidget {
  const AsyncActionButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.icon,
    this.tonal = false,
    this.isBusy = false,
    this.busyLabel,
    this.onCancel,
    this.cancelLabel = '取消',
  });

  final String label;
  final VoidCallback? onPressed;
  final IconData? icon;
  final bool tonal;
  final bool isBusy;
  final String? busyLabel;
  final VoidCallback? onCancel;
  final String cancelLabel;

  @override
  Widget build(BuildContext context) {
    final Widget labelWidget = isBusy
        ? Row(
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              const SizedBox(
                width: 16,
                height: 16,
                child: CircularProgressIndicator(strokeWidth: 2),
              ),
              const SizedBox(width: 8),
              Text(busyLabel ?? label),
            ],
          )
        : Text(label);

    final VoidCallback? effectiveOnPressed = isBusy ? null : onPressed;

    final Widget button;
    if (icon == null) {
      button = tonal
          ? FilledButton.tonal(
              onPressed: effectiveOnPressed,
              child: labelWidget,
            )
          : FilledButton(onPressed: effectiveOnPressed, child: labelWidget);
    } else {
      button = tonal
          ? FilledButton.tonalIcon(
              onPressed: effectiveOnPressed,
              icon: Icon(icon),
              label: labelWidget,
            )
          : FilledButton.icon(
              onPressed: effectiveOnPressed,
              icon: Icon(icon),
              label: labelWidget,
            );
    }

    final VoidCallback? cancelCallback = isBusy ? onCancel : null;
    if (cancelCallback == null) {
      return button;
    }

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: <Widget>[
        button,
        const SizedBox(width: 4),
        TextButton.icon(
          onPressed: cancelCallback,
          icon: const Icon(Icons.close_rounded, size: 16),
          label: Text(cancelLabel),
        ),
      ],
    );
  }
}
