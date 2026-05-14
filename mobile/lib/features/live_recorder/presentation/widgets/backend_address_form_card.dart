import 'package:flutter/material.dart';
import 'package:live_recorder_mobile/core/widgets/app_card.dart';

class BackendAddressFormCard extends StatelessWidget {
  const BackendAddressFormCard({
    super.key,
    required this.title,
    required this.description,
    required this.controller,
    required this.actionLabel,
    required this.onSubmit,
    required this.isSubmitting,
    this.errorText,
    this.note,
    this.onFieldSubmitted,
  });

  final String title;
  final String description;
  final TextEditingController controller;
  final String actionLabel;
  final VoidCallback onSubmit;
  final bool isSubmitting;
  final String? errorText;
  final String? note;
  final ValueChanged<String>? onFieldSubmitted;

  @override
  Widget build(BuildContext context) {
    return AppCard(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          Text(
            title,
            style: const TextStyle(
              color: Color(0xFF0F172A),
              fontSize: 24,
              fontWeight: FontWeight.w800,
            ),
          ),
          const SizedBox(height: 10),
          Text(
            description,
            style: const TextStyle(
              color: Color(0xFF64748B),
              height: 1.6,
            ),
          ),
          if (note != null) ...<Widget>[
            const SizedBox(height: 18),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.all(14),
              decoration: BoxDecoration(
                color: const Color(0xFFEFF6FF),
                borderRadius: BorderRadius.circular(16),
              ),
              child: Text(
                note!,
                style: const TextStyle(
                  color: Color(0xFF1D4ED8),
                  height: 1.5,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ),
          ],
          const SizedBox(height: 20),
          TextField(
            controller: controller,
            keyboardType: TextInputType.url,
            textInputAction: TextInputAction.done,
            autocorrect: false,
            enableSuggestions: false,
            onSubmitted: onFieldSubmitted,
            decoration: const InputDecoration(
              labelText: '后端地址',
              hintText: 'https://api.example.com',
              helperText: '支持 http/https，可保留子路径，例如 https://example.com/live-recorder',
              prefixIcon: Icon(Icons.link_rounded),
            ),
          ),
          if (errorText != null) ...<Widget>[
            const SizedBox(height: 14),
            Text(
              errorText!,
              style: const TextStyle(
                color: Color(0xFFDC2626),
                height: 1.5,
              ),
            ),
          ],
          const SizedBox(height: 20),
          SizedBox(
            width: double.infinity,
            child: FilledButton(
              onPressed: isSubmitting ? null : onSubmit,
              child: isSubmitting
                  ? const SizedBox(
                      width: 18,
                      height: 18,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    )
                  : Text(actionLabel),
            ),
          ),
        ],
      ),
    );
  }
}
