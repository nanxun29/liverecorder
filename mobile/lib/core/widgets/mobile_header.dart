import 'package:flutter/material.dart';

class MobileHeader extends StatelessWidget {
  const MobileHeader({
    super.key,
    required this.eyebrow,
    required this.title,
    this.trailing,
    this.userInitials = 'L',
    this.onNotificationsPressed,
    this.onProfilePressed,
  });

  final String eyebrow;
  final String title;
  final Widget? trailing;
  final String userInitials;
  final VoidCallback? onNotificationsPressed;
  final VoidCallback? onProfilePressed;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: <Widget>[
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: <Widget>[
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    Text(
                      eyebrow,
                      style: const TextStyle(
                        color: Color(0xFF64748B),
                        fontSize: 12,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      title,
                      style: const TextStyle(
                        color: Color(0xFF0F172A),
                        fontSize: 28,
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                  ],
                ),
              ),
              IconButton.filledTonal(
                onPressed: onNotificationsPressed,
                icon: const Icon(Icons.notifications_none_rounded),
              ),
              const SizedBox(width: 8),
              GestureDetector(
                onTap: onProfilePressed,
                child: CircleAvatar(
                  radius: 20,
                  backgroundColor: const Color(0xFFE0ECFF),
                  foregroundColor: const Color(0xFF2563EB),
                  child: Text(
                    userInitials,
                    style: const TextStyle(fontWeight: FontWeight.w800),
                  ),
                ),
              ),
            ],
          ),
          if (trailing != null) ...<Widget>[
            const SizedBox(height: 16),
            trailing!,
          ],
        ],
      ),
    );
  }
}
